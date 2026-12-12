using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

public class FloorRunnerManager : MonoBehaviour
{
    [Header("References")]
    public PoseUdpReceiver poseReceiver;
    public Transform playerVisual;
    public GameObject coinPrefab;
    public GameObject barrierPrefab;
    public ParticleSystem coinBurstPrefab;
    public ParticleSystem hitBurstPrefab;

    [Header("Audio")]
    public AudioSource bgmSource;
    public AudioSource sfxSource;
    public AudioClip canCanClip;
    public AudioClip coinClip;
    public AudioClip hitClip;
    public AudioClip jumpClip;

    [Header("Track & Gameplay")]
    public float[] laneX = { -2.2f, 0f, 2.2f };
    public float spawnZ = 35f;
    public float playerZ = 0f;
    public float baseSpeed = 14f;
    public float spawnInterval = 1.15f;
    public TMP_Text scoreText;
    public GameObject gameOverPanel;

    private int _score = 0;
    private bool _isGameOver = false;
    private bool _prevJumping = false;
    private float _spawnTimer = 0f;
    private readonly List<RunnerItem> _items = new List<RunnerItem>();

    private class RunnerItem
    {
        public GameObject go;
        public int lane;
        public bool isCoin;
        public bool resolved;
    }

    void Start()
    {
        StartGame();
    }

    public void StartGame()
    {
        foreach (var item in _items)
            if (item.go != null) Destroy(item.go);
        _items.Clear();

        _score = 0;
        _isGameOver = false;
        _spawnTimer = 0f;
        UpdateScoreUI();
        if (gameOverPanel != null) gameOverPanel.SetActive(false);

        if (bgmSource != null && canCanClip != null)
        {
            bgmSource.clip = canCanClip;
            bgmSource.loop = true;
            if (!bgmSource.isPlaying) bgmSource.Play();
        }
    }

    // void Update()
    // {
        // // Hỗ trợ phím mũi tên/Space để test nhanh ngay trên editor khi chưa bật webcam
        // int activeLane = poseReceiver != null ? poseReceiver.currentLane : 1;
        // bool activeJump = poseReceiver != null ? poseReceiver.isJumping : false;

        // if (Input.GetKey(KeyCode.LeftArrow)) activeLane = 0;
        // else if (Input.GetKey(KeyCode.RightArrow)) activeLane = 2;
        // if (Input.GetKey(KeyCode.Space)) activeJump = true;

        // if (_isGameOver)
        // {
            // if (Input.GetKeyDown(KeyCode.R)) StartGame();
            // return;
        // }

        // // Âm thanh khi bắt đầu nhảy
        // if (activeJump && !_prevJumping && sfxSource != null && jumpClip != null)
            // sfxSource.PlayOneShot(jumpClip);
        // _prevJumping = activeJump;

        // // Di chuyển nhân vật mượt theo làn & độ cao nhảy
        // if (playerVisual != null)
        // {
            // Vector3 targetPos = new Vector3(laneX[activeLane], activeJump ? 1.4f : 0.2f, playerZ);
            // playerVisual.position = Vector3.Lerp(playerVisual.position, targetPos, Time.deltaTime * 15f);
        // }

        // // Sinh chướng ngại vật & xu
        // _spawnTimer += Time.deltaTime;
        // if (_spawnTimer >= spawnInterval)
        // {
            // _spawnTimer = 0f;
            // SpawnItem();
        // }

        // float currentSpeed = baseSpeed + (_score * 0.02f);

        // for (int i = _items.Count - 1; i >= 0; i--)
        // {
            // var item = _items[i];
            // if (item.go == null) { _items.RemoveAt(i); continue; }

            // item.go.transform.Translate(Vector3.back * currentSpeed * Time.deltaTime, Space.World);
            // if (item.isCoin)
                // item.go.transform.Rotate(Vector3.up * 180f * Time.deltaTime);

            // float z = item.go.transform.position.z;

            // // Vùng va chạm quanh playerZ
            // if (!item.resolved && Mathf.Abs(z - playerZ) < 0.8f && item.lane == activeLane)
            // {
                // if (item.isCoin)
                // {
                    // item.resolved = true;
                    // _score += 10;
                    // UpdateScoreUI();
                    // SpawnBurst(coinBurstPrefab, item.go.transform.position);
                    // PlaySfx(coinClip);
                    // Destroy(item.go);
                    // _items.RemoveAt(i);
                    // continue;
                // }
                // else if (!activeJump) // Chạm rào chắn khi không nhảy
                // {
                    // item.resolved = true;
                    // SpawnBurst(hitBurstPrefab, item.go.transform.position);
                    // PlaySfx(hitClip);
                    // TriggerGameOver();
                    // return;
                // }
            // }

            // if (z < -4f)
            // {
                // Destroy(item.go);
                // _items.RemoveAt(i);
            // }
        // }
    // }
	
	void Update()
    {
        int activeLane = poseReceiver != null ? poseReceiver.currentLane : 1;

        if (Input.GetKey(KeyCode.LeftArrow)) activeLane = 0;
        else if (Input.GetKey(KeyCode.RightArrow)) activeLane = 2;

        if (_isGameOver)
        {
            if (Input.GetKeyDown(KeyCode.R)) StartGame();
            return;
        }

        // Di chuyển nhân vật mượt theo làn (0, 1, 2) ở độ cao cố định trên mặt đường
        if (playerVisual != null)
        {
            Vector3 targetPos = new Vector3(laneX[activeLane], 0.2f, playerZ);
            playerVisual.position = Vector3.Lerp(playerVisual.position, targetPos, Time.deltaTime * 15f);
        }

        // Sinh chướng ngại vật & xu
        _spawnTimer += Time.deltaTime;
        if (_spawnTimer >= spawnInterval)
        {
            _spawnTimer = 0f;
            SpawnItem();
        }

        float currentSpeed = baseSpeed + (_score * 0.02f);

        for (int i = _items.Count - 1; i >= 0; i--)
        {
            var item = _items[i];
            if (item.go == null) { _items.RemoveAt(i); continue; }

            item.go.transform.Translate(Vector3.back * currentSpeed * Time.deltaTime, Space.World);
            if (item.isCoin)
                item.go.transform.Rotate(Vector3.up * 180f * Time.deltaTime);

            float z = item.go.transform.position.z;

            if (!item.resolved && Mathf.Abs(z - playerZ) < 0.8f && item.lane == activeLane)
            {
                if (item.isCoin)
                {
                    item.resolved = true;
                    _score += 10;
                    UpdateScoreUI();
                    SpawnBurst(coinBurstPrefab, item.go.transform.position);
                    PlaySfx(coinClip);
                    Destroy(item.go);
                    _items.RemoveAt(i);
                    continue;
                }
                else // Đụng rào chắn cùng làn (không còn nhảy qua được)
                {
                    item.resolved = true;
                    SpawnBurst(hitBurstPrefab, item.go.transform.position);
                    PlaySfx(hitClip);
                    TriggerGameOver();
                    return;
                }
            }

            if (z < -4f)
            {
                Destroy(item.go);
                _items.RemoveAt(i);
            }
        }
    }


    private void SpawnItem()
    {
        int lane = UnityEngine.Random.Range(0, 3);
        bool isCoin = UnityEngine.Random.value < 0.45f;
        GameObject prefab = isCoin ? coinPrefab : barrierPrefab;
        float yPos = isCoin ? 0.8f : 0.5f;

        GameObject go = Instantiate(prefab, new Vector3(laneX[lane], yPos, spawnZ), Quaternion.identity);
        _items.Add(new RunnerItem { go = go, lane = lane, isCoin = isCoin, resolved = false });
    }

    private void SpawnBurst(ParticleSystem burstPrefab, Vector3 pos)
    {
        if (burstPrefab == null) return;
        ParticleSystem ps = Instantiate(burstPrefab, pos, Quaternion.identity);
        ps.Play();
        Destroy(ps.gameObject, ps.main.duration + ps.main.startLifetime.constantMax + 0.5f);
    }

    private void PlaySfx(AudioClip clip)
    {
        if (sfxSource != null && clip != null)
            sfxSource.PlayOneShot(clip);
    }

    private void UpdateScoreUI()
    {
        if (scoreText != null) scoreText.text = $"ĐIỂM: {_score}";
    }

    private void TriggerGameOver()
    {
        _isGameOver = true;

        if (bgmSource != null && bgmSource.isPlaying)
            bgmSource.Stop();

        if (gameOverPanel != null) gameOverPanel.SetActive(true);
    }
}