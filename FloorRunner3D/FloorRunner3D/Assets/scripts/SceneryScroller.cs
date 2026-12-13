using UnityEngine;

public class SceneryScroller : MonoBehaviour
{
    [Header("Tốc độ & Vòng lặp")]
    public float moveSpeed = 12f;        // Chỉnh bằng tốc độ chạy của Coin/Barrier trong FloorRunnerManager
    public float despawnZ = -8f;         // Qua mốc này sẽ nhảy lên đầu đường
    public float spacingZ = 8f;          // Khoảng cách giữa các cặp cột (lúc nãy bạn đặt là 8)
    public int totalPairs = 6;           // Tổng số cặp cột đang có (PillarPair_1 -> 6)

    [Header("Tham chiếu các cặp cột")]
    public Transform[] pillarPairs;

    void Update()
    {
        // Nhấn R hoặc khi Game Over nếu muốn dừng trôi thì có thể mở rộng thêm sau
        float step = moveSpeed * Time.deltaTime;
        float loopLength = spacingZ * totalPairs;

        for (int i = 0; i < pillarPairs.Length; i++)
        {
            if (pillarPairs[i] == null) continue;

            // Cho cột trôi về phía camera (-Z)
            pillarPairs[i].Translate(Vector3.back * step, Space.World);

            // Khi trôi qua lưng camera thì vòng lên đầu đường
            if (pillarPairs[i].position.z < despawnZ)
            {
                Vector3 pos = pillarPairs[i].position;
                pos.z += loopLength;
                pillarPairs[i].position = pos;
            }
        }
    }
}