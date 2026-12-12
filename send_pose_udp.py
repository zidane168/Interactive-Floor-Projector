import socket

sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
UNITY_ADDR = ("127.0.0.1", 5055)

def send_pose_to_unity(lane: int, is_jumping: bool):
    payload = f"lane:{lane},jump:{1 if is_jumping else 0}".encode("utf-8")
    sock.sendto(payload, UNITY_ADDR)