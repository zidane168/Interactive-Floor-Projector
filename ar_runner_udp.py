import os
import cv2
import json
import socket
import time
import mediapipe as mp
from mediapipe.tasks import python
from mediapipe.tasks.python import vision

# --- CẤU HÌNH UDP ---
UDP_IP = "127.0.0.1"
UDP_PORT = 5055
sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)

# --- KIỂM TRA FILE MODEL .TASK ---
BASE_DIR = os.path.dirname(os.path.abspath(__file__))
MODEL_PATH = os.path.join(BASE_DIR, "pose_landmarker_lite.task")
if not os.path.exists(MODEL_PATH):
    raise FileNotFoundError(
        f"Khong tim thay model tai: {MODEL_PATH}\n"
        "Hay tai 'pose_landmarker_lite.task' va dat cung thu muc voi ar_runner_udp.py."
    )

# --- CẤU HÌNH WEBCAM REAL-TIME (KHÔNG BUFFER) ---
cap = cv2.VideoCapture(0, cv2.CAP_DSHOW)
if not cap.isOpened():
    cap = cv2.VideoCapture(0)

cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)
cap.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
cap.set(cv2.CAP_PROP_FRAME_HEIGHT, 360)
cap.set(cv2.CAP_PROP_FPS, 60)

# --- CẤU HÌNH MEDIAPIPE POSE LANDMARKER ---
base_options = python.BaseOptions(model_asset_path=MODEL_PATH)
options = vision.PoseLandmarkerOptions(
    base_options=base_options,
    running_mode=vision.RunningMode.VIDEO,
    num_poses=1,
    min_pose_detection_confidence=0.5,
    min_pose_presence_confidence=0.5,
    min_tracking_confidence=0.5,
)
landmarker = vision.PoseLandmarker.create_from_options(options)

POSE_CONNECTIONS = [
    (11, 12), (11, 13), (13, 15), (12, 14), (14, 16),
    (11, 23), (12, 24), (23, 24),
    (23, 25), (25, 27), (24, 26), (26, 28)
]

# --- THAM SỐ ĐIỀU KHIỂN 3 LÀN DỨT KHOÁT ---
center_x = 0.5            # Tâm chuẩn (nhấn 'C' khi đứng ở làn Giữa)
smooth_x = 0.5
ALPHA = 0.75              # Độ bám chuyển động nhanh (0.7 - 0.85)
ENTER_THRESHOLD = 0.10    # Bước lệch quá ngưỡng này mới chốt sang làn Trái (0) hoặc Phải (2)
EXIT_THRESHOLD = 0.065    # Quay về trong khoảng này mới chốt trả về làn Giữa (1)
CONFIRM_FRAMES = 2        # Số frame liên tiếp xác nhận trước khi đổi làn

current_lane = 1          # 0: Trái, 1: Giữa, 2: Phải
candidate_lane = 1
candidate_count = 0


def decide_decisive_lane(dx: float, active_lane: int) -> int:
    """Chốt làn dứt khoát có vùng đệm chống rung (hysteresis)."""
    if active_lane == 1:
        if dx < -ENTER_THRESHOLD:
            return 0
        if dx > ENTER_THRESHOLD:
            return 2
        return 1
    elif active_lane == 0:
        # Đang ở làn Trái (0): về gần tâm mới sang Giữa (1); lệch hẳn sang phải mới sang Phải (2)
        if dx > ENTER_THRESHOLD:
            return 2
        if dx > -EXIT_THRESHOLD:
            return 1
        return 0
    else:  # active_lane == 2
        # Đang ở làn Phải (2): về gần tâm mới sang Giữa (1); lệch hẳn sang trái mới sang Trái (0)
        if dx < -ENTER_THRESHOLD:
            return 0
        if dx < EXIT_THRESHOLD:
            return 1
        return 2


print("=== AR FLOOR RUNNER UDP (DECISIVE 3-LANE) ===")
print(" - Dung o lan GIUA va nhan 'C' de can tam")
print(" - Nhan 'Q' hoac 'ESC' de thoat")

start_time = time.perf_counter()
last_timestamp_ms = -1
prev_time = time.time()

while cap.isOpened():
    ret, frame = cap.read()
    if not ret:
        continue

    frame = cv2.flip(frame, 1)
    h, w, _ = frame.shape

    rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
    mp_image = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)

    timestamp_ms = int((time.perf_counter() - start_time) * 1000)
    if timestamp_ms <= last_timestamp_ms:
        timestamp_ms = last_timestamp_ms + 1
    last_timestamp_ms = timestamp_ms

    result = landmarker.detect_for_video(mp_image, timestamp_ms)

    raw_x = smooth_x
    detected = False

    if result.pose_landmarks and len(result.pose_landmarks) > 0:
        landmarks = result.pose_landmarks[0]

        left_hip = landmarks[23]
        right_hip = landmarks[24]
        hip_vis_l = left_hip.visibility if left_hip.visibility is not None else 1.0
        hip_vis_r = right_hip.visibility if right_hip.visibility is not None else 1.0

        if hip_vis_l > 0.4 and hip_vis_r > 0.4:
            raw_x = (left_hip.x + right_hip.x) * 0.5
            detected = True
        else:
            left_sh = landmarks[11]
            right_sh = landmarks[12]
            raw_x = (left_sh.x + right_sh.x) * 0.5
            detected = True

        smooth_x = ALPHA * raw_x + (1.0 - ALPHA) * smooth_x
        dx = smooth_x - center_x

        desired_lane = decide_decisive_lane(dx, current_lane)
        if desired_lane == candidate_lane:
            candidate_count += 1
        else:
            candidate_lane = desired_lane
            candidate_count = 1

        if candidate_count >= CONFIRM_FRAMES and current_lane != candidate_lane:
            current_lane = candidate_lane

        for lm in landmarks:
            px = int(lm.x * w)
            py = int(lm.y * h)
            if 0 <= px < w and 0 <= py < h:
                cv2.circle(frame, (px, py), 3, (0, 255, 255), -1)

        for idx_a, idx_b in POSE_CONNECTIONS:
            a = landmarks[idx_a]
            b = landmarks[idx_b]
            pa = (int(a.x * w), int(a.y * h))
            pb = (int(b.x * w), int(b.y * h))
            cv2.line(frame, pa, pb, (0, 220, 0), 2)

    payload = {
        "lane": current_lane,
        "x": round(smooth_x, 4),
        "detected": detected
    }
    sock.sendto(json.dumps(payload).encode("utf-8"), (UDP_IP, UDP_PORT))

    # Vẽ vạch tâm, vạch thoát làn và vạch chốt vào làn
    cx_px = int(center_x * w)
    enter_l_px = int((center_x - ENTER_THRESHOLD) * w)
    enter_r_px = int((center_x + ENTER_THRESHOLD) * w)
    exit_l_px = int((center_x - EXIT_THRESHOLD) * w)
    exit_r_px = int((center_x + EXIT_THRESHOLD) * w)
    cur_px = int(smooth_x * w)

    cv2.line(frame, (cx_px, 0), (cx_px, h), (255, 255, 0), 1)
    cv2.line(frame, (exit_l_px, 0), (exit_l_px, h), (180, 180, 180), 1)
    cv2.line(frame, (exit_r_px, 0), (exit_r_px, h), (180, 180, 180), 1)
    cv2.line(frame, (enter_l_px, 0), (enter_l_px, h), (0, 180, 255), 2)
    cv2.line(frame, (enter_r_px, 0), (enter_r_px, h), (0, 180, 255), 2)
    cv2.circle(frame, (cur_px, h // 2), 10, (0, 255, 0), -1)

    fps = 1.0 / max(time.time() - prev_time, 1e-5)
    prev_time = time.time()

    lane_names = ["TRAI (0)", "GIUA (1)", "PHAI (2)"]
    cv2.putText(frame, f"Lane: {lane_names[current_lane]} | FPS: {int(fps)}", (15, 30),
                cv2.FONT_HERSHEY_SIMPLEX, 0.75, (0, 255, 0), 2)
    cv2.putText(frame, "Bam 'C' can tam | 'Q' thoat", (15, h - 15),
                cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 255), 1)

    cv2.imshow("AR Runner Pose Tracker", frame)
    key = cv2.waitKey(1) & 0xFF

    if key in (ord('c'), ord('C')):
        center_x = smooth_x
        current_lane = 1
        candidate_lane = 1
        candidate_count = 0
        print(f"[CALIBRATED] Tam moi center_x = {center_x:.3f}")
    elif key in (ord('q'), ord('Q'), 27):
        break

landmarker.close()
cap.release()
cv2.destroyAllWindows()
sock.close()