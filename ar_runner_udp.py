import os
import socket
import time
import cv2
import mediapipe as mp
from mediapipe.tasks import python
from mediapipe.tasks.python import vision
import numpy as np

MODEL_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "pose_landmarker_lite.task")
UNITY_ADDR = ("127.0.0.1", 5055)

LEFT_HIP_IDX = 23
RIGHT_HIP_IDX = 24

# Ngưỡng đổi làn có vùng đệm (hysteresis) để tránh rung qua lại ở ranh giới
# Khi đang ở làn 1 (Giữa): sang trái khi x < 0.36, sang phải khi x > 0.64
# Khi đã sang làn 0 (Trái): chỉ quay lại làn 1 khi x > 0.42
# Khi đã sang làn 2 (Phải): chỉ quay lại làn 1 khi x < 0.58

# LEFT_ENTER_X = 0.36
LEFT_ENTER_X = 0.4
LEFT_EXIT_X = 0.42
# RIGHT_ENTER_X = 0.64
RIGHT_ENTER_X = 0.60
# RIGHT_EXIT_X = 0.58

LEFT_EXIT_X = 0.44, 
RIGHT_EXIT_X = 0.56

STABLE_FRAMES_REQUIRED = 3  # Cần giữ ở vùng mới 3 frame liên tiếp mới chốt đổi làn


def create_pose_landmarker():
    if not os.path.exists(MODEL_PATH):
        raise FileNotFoundError(f"Không tìm thấy model tại: {MODEL_PATH}")

    base_options = python.BaseOptions(model_asset_path=MODEL_PATH)
    options = vision.PoseLandmarkerOptions(
        base_options=base_options,
        running_mode=vision.RunningMode.VIDEO,
        num_poses=1,
        min_pose_detection_confidence=0.6,
        min_pose_presence_confidence=0.6,
        min_tracking_confidence=0.6,
    )
    return vision.PoseLandmarker.create_from_options(options)


def compute_next_lane(x: float, current_lane: int) -> int:
    if current_lane == 1:
        if x < LEFT_ENTER_X:
            return 0
        if x > RIGHT_ENTER_X:
            return 2
        return 1
    elif current_lane == 0:
        if x > LEFT_EXIT_X:
            return 2 if x > RIGHT_ENTER_X else 1
        return 0
    else:  # current_lane == 2
        if x < RIGHT_EXIT_X:
            return 0 if x < LEFT_ENTER_X else 1
        return 2


def draw_lane_guides(frame, current_lane: int):
    h, w, _ = frame.shape
    x_l_enter = int(LEFT_ENTER_X * w)
    x_r_enter = int(RIGHT_ENTER_X * w)

    # Vẽ 2 đường ranh giới vùng giữa
    cv2.line(frame, (x_l_enter, 0), (x_l_enter, h), (0, 255, 255), 2)
    cv2.line(frame, (x_r_enter, 0), (x_r_enter, h), (0, 255, 255), 2)

    labels = [
        ("LAN 0 (TRAI)", int(w * 0.18)),
        ("LAN 1 (GIUA)", int(w * 0.50)),
        ("LAN 2 (PHAI)", int(w * 0.82)),
    ]
    for idx, (text, lx) in enumerate(labels):
        color = (0, 255, 0) if idx == current_lane else (200, 200, 200)
        cv2.putText(frame, text, (lx - 70, h - 25), cv2.FONT_HERSHEY_SIMPLEX, 0.65, color, 2)


def main():
    landmarker = create_pose_landmarker()
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)

    cap = cv2.VideoCapture(0)
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)

    start_time = time.time()
    frame_idx = 0

    smooth_x = None
    alpha = 0.35

    current_lane = 1
    candidate_lane = 1
    candidate_count = 0

    try:
        while cap.isOpened():
            ret, frame = cap.read()
            if not ret:
                break

            frame = cv2.flip(frame, 1)
            h, w, _ = frame.shape

            rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
            mp_image = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)

            frame_idx += 1
            timestamp_ms = max(frame_idx * 33, int((time.time() - start_time) * 1000))
            result = landmarker.detect_for_video(mp_image, timestamp_ms)

            has_person = False

            if result.pose_landmarks and len(result.pose_landmarks) > 0:
                landmarks = result.pose_landmarks[0]
                if len(landmarks) > RIGHT_HIP_IDX:
                    left_hip = landmarks[LEFT_HIP_IDX]
                    right_hip = landmarks[RIGHT_HIP_IDX]

                    left_vis = getattr(left_hip, "visibility", 1.0)
                    right_vis = getattr(right_hip, "visibility", 1.0)

                    if left_vis >= 0.5 and right_vis >= 0.5:
                        has_person = True
                        raw_x = (left_hip.x + right_hip.x) / 2.0
                        raw_y = (left_hip.y + right_hip.y) / 2.0

                        smooth_x = raw_x if smooth_x is None else (alpha * raw_x + (1.0 - alpha) * smooth_x)

                        desired_lane = compute_next_lane(smooth_x, current_lane)
                        if desired_lane == candidate_lane:
                            candidate_count += 1
                        else:
                            candidate_lane = desired_lane
                            candidate_count = 1

                        if candidate_count >= STABLE_FRAMES_REQUIRED:
                            current_lane = candidate_lane

                        # Vẽ điểm đánh dấu trung tâm hông để dễ căn chỉnh
                        hx = int(smooth_x * w)
                        hy = int(raw_y * h)
                        cv2.circle(frame, (hx, hy), 10, (0, 255, 0), -1)

            if not has_person:
                candidate_count = 0

            # Luôn gửi jump:0 vì đã bỏ tính năng nhảy
            msg = f"lane:{current_lane},jump:0".encode("utf-8")
            sock.sendto(msg, UNITY_ADDR)

            draw_lane_guides(frame, current_lane)
            status = f"Lane: {current_lane} | Person: {'OK' if has_person else 'NO'}"
            cv2.putText(frame, status, (20, 40), cv2.FONT_HERSHEY_SIMPLEX, 0.8, (0, 255, 0), 2)

            cv2.imshow("Webcam Tracker -> Unity", frame)

            if (cv2.waitKey(1) & 0xFF) == ord("q"):
                break
    finally:
        cap.release()
        cv2.destroyAllWindows()
        landmarker.close()
        sock.close()


if __name__ == "__main__":
    main()