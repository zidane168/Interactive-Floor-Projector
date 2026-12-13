using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;

public class FloorRunnerManager : MonoBehaviour
{
    [Header("Tham chiếu Player & UDP")]
    public Transform player;
    public PoseUdpReceiver udpReceiver;
    public bool allowKeyboardOverride = true;

    [Header("Thông số 3 làn chuẩn (-2.2, 0, 2.2)")]
    public float[] laneX = new float[] { -2.2f, 0f, 2.2f };
    public float laneSwitchSpeed = 28f; // Tốc độ lướt sang làn mới (cao = phản hồi tức thì)

    [Header("Prefabs & Spawn")]
    public GameObject coinPrefab;
    public GameObject barrierPrefab;
    public float spawnZ = 42f;
    public float despawnZ = -8f;
    public float moveSpeed = 12f;
    public float spawnInterval = 2.0f;
	
	[Range(0f, 1f)]
	public float barrierSpawnChance = 0.25f; // Tỷ lệ có rào chắn mỗi lượt (0.55 = ít hơn)

    [Header("Khoảng cách va chạm")]
    public float coinCollectRadius = 1.1f;
    public float barrierHitRadius = 0.95f;

    [Header("UI & Hiệu ứng")]
    public TextMeshProUGUI scoreText;
    public GameObject gameOverPanel;
    public ParticleSystem coinCollectFx;

    [Header("Âm thanh")]
    public AudioSource bgmSource;
    public AudioSource sfxSource;
    public AudioClip coinClip;
    public AudioClip hitClip;

    private int targetLane = 1;
    private int score = 0;
    private bool isGameOver = false;
    private float spawnTimer = 0f;

    private readonly List<GameObject> activeCoins = new List<GameObject>();
    private readonly List<GameObject> activeBarriers = new List<GameObject>();

    void Start()
    {
        // Mở khóa FPS để giảm tối đa độ trễ hiển thị
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 60;

        if (gameOverPanel != null)
            gameOverPanel.SetActive(false);

        UpdateScoreUI();

        if (bgmSource != null && !bgmSource.isPlaying)
            bgmSource.Play();
    }

    void Update()
    {
        // Bấm R bất cứ lúc nào để chơi lại
        if (Input.GetKeyDown(KeyCode.R))
        {
            RestartGame();
            return;
        }

        if (isGameOver) return;

        HandleLaneInput();
        MovePlayerToLane();
        HandleSpawning();
        UpdateObjects();
    }

    private void HandleLaneInput()
    {
        // Nhận làn từ Python UDP nếu đang phát hiện người chơi
        if (udpReceiver != null && udpReceiver.isDetected)
        {
            targetLane = Mathf.Clamp(udpReceiver.currentLane, 0, laneX.Length - 1);
        }

        // Hỗ trợ phím mũi tên / A-D để test nhanh trên máy tính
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

    // private void MovePlayerToLane()
    // {
        // if (player == null) return;

        // Vector3 pos = player.position;
        // float desiredX = laneX[targetLane];
        // pos.x = Mathf.MoveTowards(pos.x, desiredX, laneSwitchSpeed * Time.deltaTime);
        // player.position = pos;
    // }
	
	private void MovePlayerToLane()
	{
		if (player == null || laneX == null || laneX.Length == 0) return;

		int safeLane = Mathf.Clamp(targetLane, 0, laneX.Length - 1);
		float desiredX = laneX[safeLane];
		Vector3 pos = player.position;

		pos.x = Mathf.MoveTowards(pos.x, desiredX, laneSwitchSpeed * Time.deltaTime);
		if (Mathf.Abs(pos.x - desiredX) < 0.01f)
		{
			pos.x = desiredX;
		}

		player.position = pos;
	}

    private void HandleSpawning()
    {
        spawnTimer += Time.deltaTime;
        if (spawnTimer < spawnInterval) return;
        spawnTimer = 0f;

        int barrierLane = Random.Range(0, laneX.Length);
        int coinLane = Random.Range(0, laneX.Length);

        // Đảm bảo Coin không bao giờ trùng làn với Barrier cùng hàng
        if (coinLane == barrierLane)
        {
            coinLane = (barrierLane + Random.Range(1, laneX.Length)) % laneX.Length;
        }

        if (barrierPrefab != null && Random.value <= barrierSpawnChance)
		{
			Vector3 bPos = new Vector3(laneX[barrierLane], 0f, spawnZ);
			GameObject b = Instantiate(barrierPrefab, bPos, Quaternion.identity);
			activeBarriers.Add(b);
		}

        if (coinPrefab != null)
        {
            Vector3 cPos = new Vector3(laneX[coinLane], 0.45f, spawnZ);
            GameObject c = Instantiate(coinPrefab, cPos, Quaternion.identity);
            activeCoins.Add(c);
        }
    }

    private void UpdateObjects()
    {
        float step = moveSpeed * Time.deltaTime;
        Vector3 pPos = player != null ? player.position : Vector3.zero;

        // Cập nhật đồng xu
        for (int i = activeCoins.Count - 1; i >= 0; i--)
        {
            GameObject coin = activeCoins[i];
            if (coin == null)
            {
                activeCoins.RemoveAt(i);
                continue;
            }

            coin.transform.Translate(Vector3.back * step, Space.World);
            coin.transform.Rotate(Vector3.up, 150f * Time.deltaTime, Space.World);

            // Kiểm tra ăn xu theo khoảng cách ngang X và dọc Z
            if (Mathf.Abs(coin.transform.position.x - pPos.x) < coinCollectRadius &&
                Mathf.Abs(coin.transform.position.z - pPos.z) < coinCollectRadius)
            {
                OnCollectCoin(coin.transform.position);
                Destroy(coin);
                activeCoins.RemoveAt(i);
                continue;
            }

            if (coin.transform.position.z < despawnZ)
            {
                Destroy(coin);
                activeCoins.RemoveAt(i);
            }
        }

        // Cập nhật chướng ngại vật (Barrier)
        for (int i = activeBarriers.Count - 1; i >= 0; i--)
        {
            GameObject barrier = activeBarriers[i];
            if (barrier == null)
            {
                activeBarriers.RemoveAt(i);
                continue;
            }

            barrier.transform.Translate(Vector3.back * step, Space.World);

            if (Mathf.Abs(barrier.transform.position.x - pPos.x) < barrierHitRadius &&
                Mathf.Abs(barrier.transform.position.z - pPos.z) < barrierHitRadius)
            {
                TriggerGameOver();
                return;
            }

            if (barrier.transform.position.z < despawnZ)
            {
                Destroy(barrier);
                activeBarriers.RemoveAt(i);
            }
        }
    }

    private void OnCollectCoin(Vector3 pos)
    {
        score += 10;
        UpdateScoreUI();

        if (coinCollectFx != null)
        {
            coinCollectFx.transform.position = pos;
            coinCollectFx.Play();
        }

        if (sfxSource != null && coinClip != null)
            sfxSource.PlayOneShot(coinClip);
    }

    private void TriggerGameOver()
    {
        isGameOver = true;

        if (bgmSource != null)
            bgmSource.Stop();

        if (sfxSource != null && hitClip != null)
            sfxSource.PlayOneShot(hitClip);

        if (gameOverPanel != null)
            gameOverPanel.SetActive(true);
    }

    private void UpdateScoreUI()
    {
        if (scoreText != null)
            scoreText.text = $"SCORE: {score}";
    }

    public void RestartGame()
    {
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }
}