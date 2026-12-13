using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;

public class FloorRunnerManager : MonoBehaviour
{
    public enum EnvironmentTheme
    {
        Forest, // Khu rừng xanh
        City,   // Thành phố hiện đại
        Beach   // Bãi biển nắng vàng
    }

    [Header("Tham chiếu Player & UDP")]
    public Transform player;
    public PoseUdpReceiver udpReceiver;
    public bool allowKeyboardOverride = true;

    [Header("Thông số 3 làn chuẩn (-2.2, 0, 2.2)")]
    public float[] laneX = new float[] { -2.2f, 0f, 2.2f };
    public float laneSwitchSpeed = 35f;

    [Header("Prefabs & Spawn")]
    public GameObject coinPrefab;
    public GameObject barrierPrefab;
    public float spawnZ = 42f;
    public float despawnZ = -8f;
    public float moveSpeed = 12f;
    public float spawnInterval = 2.0f;
    [Range(0f, 1f)]
    public float barrierSpawnChance = 0.55f;

    [Header("Khoảng cách va chạm")]
    public float coinCollectRadius = 1.15f;
    public float barrierHitRadius = 0.95f;

    [Header("UI & Hiệu ứng")]
    public TMP_Text scoreText;
    public GameObject gameOverPanel;
    public ParticleSystem coinCollectFx;

    [Header("Âm thanh")]
    public AudioSource bgmSource;
    public AudioSource sfxSource;
    public AudioClip coinClip;
    public AudioClip gameOverClip;

    [Header("Cảnh quan môi trường (Rừng / Thành phố / Bãi biển)")]
    public EnvironmentTheme selectedTheme = EnvironmentTheme.Forest;
    public bool autoGenerateScenery = true;
    public int sceneryPairsCount = 14;
    public float scenerySpacing = 5.5f;

    // Trạng thái ván chơi
    private int targetLane = 1;
    private int score = 0;
    private float distanceKm = 0f;
    private float elapsedTime = 0f;
    private bool isGameOver = false;
    private float spawnTimer = 0f;

    private readonly List<GameObject> activeCoins = new List<GameObject>();
    private readonly List<GameObject> activeBarriers = new List<GameObject>();
    private readonly List<Transform> sceneryItems = new List<Transform>();
    private Transform sceneryRoot;

    private void Start()
    {
        ResetRunStats();
        ApplyThemeAndBuildScenery();

        if (bgmSource != null)
        {
            bgmSource.loop = true;
            if (!bgmSource.isPlaying)
                bgmSource.Play();
        }
    }

    private void Update()
    {
        if (isGameOver)
        {
            if (Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.Space))
            {
                RestartGame();
            }
            return;
        }

        // 1. Cộng dồn thời gian (mili-giây) và quãng đường (km)
        elapsedTime += Time.deltaTime;
        // Quy đổi tốc độ Unity sang km/h thực tế để số km tăng mượt và rõ ràng
        float simulatedSpeedKmh = moveSpeed * 3.0f; // Ví dụ moveSpeed = 12 -> 36 km/h
        distanceKm += (simulatedSpeedKmh / 3600f) * Time.deltaTime;

        UpdateHudUI();

        // 2. Điều khiển làn & di chuyển nhân vật
        HandleLaneInput();
        MovePlayerToLane();

        // 3. Sinh coin & rào chắn
        HandleSpawning();

        // 4. Di chuyển vật thể, cảnh quan & kiểm tra va chạm
        UpdateObjectsAndCollisions();
        UpdateSceneryMovement();
    }

    /// <summary>
    /// Reset toàn bộ điểm, km, thời gian và dọn vật thể cũ khi bắt đầu / chơi lại
    /// </summary>
    public void ResetRunStats()
    {
        score = 0;
        distanceKm = 0f;
        elapsedTime = 0f;
        isGameOver = false;
        spawnTimer = 0f;
        targetLane = 1;

        if (gameOverPanel != null)
            gameOverPanel.SetActive(false);

        if (player != null && laneX != null && laneX.Length > 1)
        {
            Vector3 p = player.position;
            p.x = laneX[1];
            player.position = p;
        }

        ClearList(activeCoins);
        ClearList(activeBarriers);
        UpdateHudUI();
    }

    public void RestartGame()
    {
        Time.timeScale = 1f;
        ResetRunStats();

        if (bgmSource != null && !bgmSource.isPlaying)
            bgmSource.Play();
    }

    public void ReloadWholeScene()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void UpdateHudUI()
    {
        if (scoreText == null) return;

        int minutes = Mathf.FloorToInt(elapsedTime / 60f);
        int seconds = Mathf.FloorToInt(elapsedTime % 60f);
        int milliseconds = Mathf.FloorToInt((elapsedTime * 1000f) % 1000f);

        // Hiển thị cùng 1 hàng trên cùng: SCORE | KM | THỜI GIAN (ms)
        scoreText.text = $"SCORE: {score}   |   KM: {distanceKm:F3} km   |   TIME: {minutes:00}:{seconds:00}.{milliseconds:000}";
    }

    private void HandleLaneInput()
    {
        if (udpReceiver != null)
        {
            targetLane = Mathf.Clamp(udpReceiver.currentLane, 0, laneX.Length - 1);
        }

        if (allowKeyboardOverride)
        {
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))
            {
                targetLane = Mathf.Max(0, targetLane - 1);
            }
            else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
            {
                targetLane = Mathf.Min(laneX.Length - 1, targetLane + 1);
            }
        }
    }

    private void MovePlayerToLane()
    {
        if (player == null || laneX == null || laneX.Length == 0) return;

        int safeLane = Mathf.Clamp(targetLane, 0, laneX.Length - 1);
        float desiredX = laneX[safeLane];
        Vector3 pos = player.position;

        pos.x = Mathf.MoveTowards(pos.x, desiredX, laneSwitchSpeed * Time.deltaTime);
        if (Mathf.Abs(pos.x - desiredX) < 0.01f)
            pos.x = desiredX;

        player.position = pos;
    }

    private void HandleSpawning()
    {
        spawnTimer += Time.deltaTime;
        if (spawnTimer < spawnInterval) return;
        spawnTimer = 0f;

        int coinLane = Random.Range(0, laneX.Length);
        int barrierLane = Random.Range(0, laneX.Length);
        if (barrierLane == coinLane)
        {
            barrierLane = (coinLane + 1) % laneX.Length;
        }

        // Sinh coin (+10 điểm mỗi túi)
        if (coinPrefab != null)
        {
            Vector3 cPos = new Vector3(laneX[coinLane], 0.65f, spawnZ);
            GameObject c = Instantiate(coinPrefab, cPos, Quaternion.identity);
            activeCoins.Add(c);
        }

        // Sinh rào chắn với tỷ lệ vừa phải
        if (barrierPrefab != null && Random.value <= barrierSpawnChance)
        {
            Vector3 bPos = new Vector3(laneX[barrierLane], 0f, spawnZ);
            GameObject b = Instantiate(barrierPrefab, bPos, Quaternion.identity);
            activeBarriers.Add(b);
        }
    }

    private void UpdateObjectsAndCollisions()
    {
        Vector3 playerPos = player != null ? player.position : Vector3.zero;

        // Xử lý Coin
        for (int i = activeCoins.Count - 1; i >= 0; i--)
        {
            GameObject c = activeCoins[i];
            if (c == null)
            {
                activeCoins.RemoveAt(i);
                continue;
            }

            c.transform.Translate(Vector3.back * moveSpeed * Time.deltaTime, Space.World);
            c.transform.Rotate(Vector3.up, 140f * Time.deltaTime, Space.World);

            float distXZ = Vector2.Distance(
                new Vector2(c.transform.position.x, c.transform.position.z),
                new Vector2(playerPos.x, playerPos.z)
            );

            if (distXZ <= coinCollectRadius)
            {
                // Cộng 10 điểm mỗi lần ăn coin
                score += 10;
                UpdateHudUI();

                // Kích hoạt hiệu ứng nổ rực rỡ ngay tại vị trí ăn coin
                TriggerCoinExplosion(c.transform.position);

                if (sfxSource != null && coinClip != null)
                    sfxSource.PlayOneShot(coinClip);

                Destroy(c);
                activeCoins.RemoveAt(i);
                continue;
            }

            if (c.transform.position.z < despawnZ)
            {
                Destroy(c);
                activeCoins.RemoveAt(i);
            }
        }

        // Xử lý Barrier
        for (int i = activeBarriers.Count - 1; i >= 0; i--)
        {
            GameObject b = activeBarriers[i];
            if (b == null)
            {
                activeBarriers.RemoveAt(i);
                continue;
            }

            b.transform.Translate(Vector3.back * moveSpeed * Time.deltaTime, Space.World);

            float distXZ = Vector2.Distance(
                new Vector2(b.transform.position.x, b.transform.position.z),
                new Vector2(playerPos.x, playerPos.z)
            );

            if (distXZ <= barrierHitRadius)
            {
                TriggerGameOver();
                return;
            }

            if (b.transform.position.z < despawnZ)
            {
                Destroy(b);
                activeBarriers.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Tạo hiệu ứng nổ vàng lấp lánh ngay tại chỗ ăn coin (kể cả khi chưa gắn Prefab FX)
    /// </summary>
    private void TriggerCoinExplosion(Vector3 pos)
    {
        if (coinCollectFx != null)
        {
            coinCollectFx.transform.position = pos;
            coinCollectFx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            coinCollectFx.Play();
            return;
        }

        // Tự động tạo ParticleSystem nổ hạt vàng nếu chưa gán coinCollectFx
        GameObject fxObj = new GameObject("CoinBurstFX");
        fxObj.transform.position = pos + Vector3.up * 0.2f;

        ParticleSystem ps = fxObj.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.duration = 0.45f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 7.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.15f, 0.32f);
        main.startColor = new Color(1f, 0.85f, 0.1f, 1f);
        main.gravityModifier = 0.6f;

        var emission = ps.emission;
        emission.rateOverTime = 0;
        emission.SetBursts(new ParticleSystem.Burst[] { new ParticleSystem.Burst(0f, 22) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.25f;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        Shader unlitShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (unlitShader == null) unlitShader = Shader.Find("Sprites/Default");
        if (unlitShader != null)
        {
            Material mat = new Material(unlitShader);
            mat.color = new Color(1f, 0.88f, 0.15f, 1f);
            renderer.material = mat;
        }

        ps.Play();
        Destroy(fxObj, 0.8f);
    }

    private void TriggerGameOver()
    {
        isGameOver = true;
        if (sfxSource != null && gameOverClip != null)
            sfxSource.PlayOneShot(gameOverClip);

        if (gameOverPanel != null)
            gameOverPanel.SetActive(true);
    }

    /// <summary>
    /// Dựng màu bầu trời & các vật thể cảnh quan 2 bên đường chạy theo Theme
    /// </summary>
    public void ApplyThemeAndBuildScenery()
    {
        if (sceneryRoot != null)
            Destroy(sceneryRoot.gameObject);
        sceneryItems.Clear();

        Camera cam = Camera.main;
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            if (selectedTheme == EnvironmentTheme.Forest)
                cam.backgroundColor = new Color(0.55f, 0.82f, 0.62f); // Xanh rừng dịu mắt
            else if (selectedTheme == EnvironmentTheme.City)
                cam.backgroundColor = new Color(0.16f, 0.22f, 0.36f); // Xanh đêm/hoàng hôn thành phố
            else
                cam.backgroundColor = new Color(0.35f, 0.78f, 0.96f); // Xanh trời biển tươi sáng
        }

        if (!autoGenerateScenery) return;

        sceneryRoot = new GameObject("GeneratedScenery").transform;

        for (int i = 0; i < sceneryPairsCount; i++)
        {
            float zPos = despawnZ + i * scenerySpacing;
            CreateSceneryItem(-1, zPos, i); // Bên trái đường
            CreateSceneryItem(1, zPos, i);  // Bên phải đường
        }
    }

    private void CreateSceneryItem(int side, float zPos, int index)
    {
        float xOffset = side * Random.Range(4.8f, 7.2f);
        GameObject item = new GameObject($"Scenery_{selectedTheme}_{side}_{index}");
        item.transform.SetParent(sceneryRoot);
        item.transform.position = new Vector3(xOffset, 0f, zPos);

        if (selectedTheme == EnvironmentTheme.Forest)
        {
            // Thân cây nâu + Tán thông xanh
            GameObject trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(trunk.GetComponent<Collider>());
            trunk.transform.SetParent(item.transform, false);
            trunk.transform.localPosition = new Vector3(0f, 0.8f, 0f);
            trunk.transform.localScale = new Vector3(0.35f, 0.8f, 0.35f);
            SetUnlitColor(trunk, new Color(0.42f, 0.26f, 0.13f));

            GameObject crown = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(crown.GetComponent<Collider>());
            crown.transform.SetParent(item.transform, false);
            float treeHeight = Random.Range(1.8f, 2.8f);
            crown.transform.localPosition = new Vector3(0f, 1.9f, 0f);
            crown.transform.localScale = new Vector3(1.6f, treeHeight, 1.6f);
            SetUnlitColor(crown, new Color(0.12f, Random.Range(0.48f, 0.68f), 0.20f));
        }
        else if (selectedTheme == EnvironmentTheme.City)
        {
            // Tòa nhà cao tầng nhiều màu sắc
            GameObject building = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(building.GetComponent<Collider>());
            building.transform.SetParent(item.transform, false);
            float h = Random.Range(3.2f, 7.5f);
            float w = Random.Range(1.6f, 2.5f);
            building.transform.localPosition = new Vector3(0f, h * 0.5f, 0f);
            building.transform.localScale = new Vector3(w, h, w);

            Color[] cityColors = {
                new Color(0.28f, 0.35f, 0.48f),
                new Color(0.36f, 0.44f, 0.58f),
                new Color(0.22f, 0.48f, 0.62f)
            };
            SetUnlitColor(building, cityColors[index % cityColors.Length]);
        }
        else // Beach
        {
            // Bãi cát vàng + Cây dừa nghiêng
            GameObject sand = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(sand.GetComponent<Collider>());
            sand.transform.SetParent(item.transform, false);
            sand.transform.localPosition = new Vector3(0f, 0.05f, 0f);
            sand.transform.localScale = new Vector3(3.2f, 0.1f, scenerySpacing);
            SetUnlitColor(sand, new Color(0.96f, 0.85f, 0.52f));

            GameObject palmTrunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(palmTrunk.GetComponent<Collider>());
            palmTrunk.transform.SetParent(item.transform, false);
            palmTrunk.transform.localPosition = new Vector3(0f, 1.3f, 0f);
            palmTrunk.transform.localRotation = Quaternion.Euler(0f, 0f, -side * 12f);
            palmTrunk.transform.localScale = new Vector3(0.25f, 1.3f, 0.25f);
            SetUnlitColor(palmTrunk, new Color(0.55f, 0.38f, 0.20f));

            GameObject leaves = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(leaves.GetComponent<Collider>());
            leaves.transform.SetParent(item.transform, false);
            leaves.transform.localPosition = new Vector3(side * 0.35f, 2.6f, 0f);
            leaves.transform.localScale = new Vector3(1.9f, 0.55f, 1.9f);
            SetUnlitColor(leaves, new Color(0.20f, 0.72f, 0.28f));
        }

        sceneryItems.Add(item.transform);
    }

    private void UpdateSceneryMovement()
    {
        if (sceneryItems.Count == 0) return;
        float totalLength = sceneryPairsCount * scenerySpacing;

        for (int i = 0; i < sceneryItems.Count; i++)
        {
            Transform t = sceneryItems[i];
            if (t == null) continue;

            t.Translate(Vector3.back * moveSpeed * Time.deltaTime, Space.World);
            if (t.position.z < despawnZ)
            {
                Vector3 p = t.position;
                p.z += totalLength;
                t.position = p;
            }
        }
    }

    private void SetUnlitColor(GameObject obj, Color color)
    {
        Renderer r = obj.GetComponent<Renderer>();
        if (r == null) return;
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader != null)
        {
            Material m = new Material(shader);
            m.color = color;
            r.material = m;
        }
    }

    private void ClearList(List<GameObject> list)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] != null)
                Destroy(list[i]);
        }
        list.Clear();
    }
}