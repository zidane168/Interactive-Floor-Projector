using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

public class PoseUdpReceiver : MonoBehaviour
{
    [Header("Cấu hình cổng UDP")]
    public int port = 5055;

    [Header("Trạng thái nhận được (Read-Only)")]
    public int currentLane = 1; // 0: Trái, 1: Giữa, 2: Phải
    public bool isDetected = false;

    private UdpClient udpClient;
    private Thread receiveThread;
    private volatile bool isRunning = false;
    private volatile int latestLane = 1;
    private volatile bool latestDetected = false;

    public int currentLane = 1; // 0: Trái, 1: Giữa, 2: Phải
    public bool isDetected = false;

    [Serializable]
    private class PosePacket
    {
        public int lane;
        public float x;
        public bool detected;
    }

    void Start()
    {
        StartUdpListener();
    }

    private void StartUdpListener()
    {
        try
        {
            udpClient = new UdpClient(port);
            udpClient.Client.ReceiveTimeout = 500;
            isRunning = true;

            receiveThread = new Thread(ReceiveLoop);
            receiveThread.IsBackground = true;
            receiveThread.Start();
            Debug.Log($"[PoseUdpReceiver] Đang lắng nghe UDP tại cổng {port}");
        }
        catch (Exception e)
        {
            Debug.LogError($"[PoseUdpReceiver] Lỗi mở cổng UDP: {e.Message}");
        }
    }

    private void ReceiveLoop()
    {
        IPEndPoint remoteEndPoint = new IPEndPoint(IPAddress.Any, 0);

        while (isRunning)
        {
            try
            {
                // Đọc gói đầu tiên (blocking tối đa 500ms)
                byte[] data = udpClient.Receive(ref remoteEndPoint);

                // Xả sạch toàn bộ các gói đang tồn đọng trong buffer, chỉ lấy gói mới nhất
                while (udpClient.Available > 0)
                {
                    data = udpClient.Receive(ref remoteEndPoint);
                }

                string json = Encoding.UTF8.GetString(data);
                PosePacket packet = JsonUtility.FromJson<PosePacket>(json);
                if (packet != null)
                {
                    latestLane = Mathf.Clamp(packet.lane, 0, 2);
                    latestDetected = packet.detected;
                }
            }
            catch (SocketException)
            {
                // Bỏ qua timeout để kiểm tra lại cờ isRunning
            }
            catch (Exception e)
            {
                if (isRunning)
                    Debug.LogWarning($"[PoseUdpReceiver] Lỗi đọc gói tin: {e.Message}");
            }
        }
    }

    void Update()
    {
        currentLane = latestLane;
        isDetected = latestDetected;
    }

    void OnDestroy()
    {
        isRunning = false;
        if (udpClient != null)
        {
            udpClient.Close();
            udpClient = null;
        }
        if (receiveThread != null && receiveThread.IsAlive)
        {
            receiveThread.Join(200);
        }
    }
}