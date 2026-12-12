using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

public class PoseUdpReceiver : MonoBehaviour
{
    public int listenPort = 5055;
    public int currentLane = 1; // 0: Trái, 1: Giữa, 2: Phải
    public bool isJumping = false;

    private UdpClient _client;
    private Thread _receiveThread;
    private volatile bool _running = true;
    private readonly object _lock = new object();
    private int _pendingLane = 1;
    private bool _pendingJump = false;

    void Start()
    {
        _client = new UdpClient(listenPort);
        _receiveThread = new Thread(ReceiveLoop) { IsBackground = true };
        _receiveThread.Start();
    }

    private void ReceiveLoop()
    {
        IPEndPoint remoteEP = new IPEndPoint(IPAddress.Any, listenPort);
        while (_running)
        {
            try
            {
                byte[] data = _client.Receive(ref remoteEP);
                string msg = Encoding.UTF8.GetString(data).Trim();
                // Định dạng kỳ vọng: "lane:1,jump:0"
                int laneVal = 1;
                bool jumpVal = false;

                foreach (string part in msg.Split(','))
                {
                    var kv = part.Split(':');
                    if (kv.Length != 2) continue;
                    if (kv[0] == "lane" && int.TryParse(kv[1], out int l))
                        laneVal = Mathf.Clamp(l, 0, 2);
                    else if (kv[0] == "jump")
                        jumpVal = (kv[1] == "1" || kv[1].ToLower() == "true");
                }

                lock (_lock)
                {
                    _pendingLane = laneVal;
                    _pendingJump = jumpVal;
                }
            }
            catch (SocketException) { break; }
            catch (Exception) { }
        }
    }

    void Update()
    {
        lock (_lock)
        {
            currentLane = _pendingLane;
            isJumping = _pendingJump;
        }
    }

    void OnDestroy()
    {
        _running = false;
        try { _client?.Close(); } catch { }
        if (_receiveThread != null && _receiveThread.IsAlive)
            _receiveThread.Join(200);
    }
}