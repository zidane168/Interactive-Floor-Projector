import os
import socket
import time
import cv2
import mediapipe as mp
from mediapipe.tasks import python
from mediapipe.tasks.python import vision

MODEL_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "pose_landmarker_lite.task")
UNITY_ADDR = ("127.0.0.1", 5055)

LEFT_HIP_IDX = 23
RIGHT_HIP_IDX = 24

# Độ rộng nửa làn tính từ tâm đứng chuẩn (0.50 sau khi bù lệch tâm)
# Chỉnh tăng/giảm HALF_CENTER_WIDTH nếu muốn 3 làn rộng hơn hoặc hẹp hơn
HALF_CENTER_WIDTH = 0.10
HYSTERESIS_MARGIN = 0.03
STABLE_FRAMES_REQUIRED = 2

# Bảng màu BGR trong OpenCV
COLOR_GREEN = (0, 255, 0)  # Chưa detect người
COLOR_RED = (0, 0, 255)    # Đã detect người & dấu hông báo làn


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
    left_enter = 0.5 - HALF_CENTER_WIDTH
    left_exit = left_enter + HYSTERESIS_MARGIN
    right_enter = 0.5 + HALF_CENTER_WIDTH
    right_exit = right_enter - HYSTERESIS_MARGIN

    if current_lane == 1:
        if x < left_enter:
            return 0
        if x > right_enter:
            return 2
        return 1
    elif current_lane == 0:
        if x > left_exit:
            return 2 if x > right_enter else 1
        return 0
    else:  # current_lane == 2
        if x < right_exit:
            return 0 if x < left_enter else 1
        return 2


def draw_lane_guides(frame, current_lane: int, has_person: bool, center_offset: float):
    h, w, _ = frame.shape

    # Quy đổi ranh giới về tọa độ khung hình thực tế theo độ lệch tâm hiện tại
    x_l_enter = int(max(0.05, min(0.95, (0.5 - HALF_CENTER_WIDTH) + center_offset)) * w)
    x_r_enter = int(max(0.05, min(0.95, (0.5 + HALF_CENTER_WIDTH) + center_offset)) * w)
    x_mid = int(max(0.05, min(0.95, 0.5 + center_offset)) * w)

    cv2.line(frame, (x_l_enter, 0), (x_l_enter, h), (0, 255, 255), 2)
    cv2.line(frame, (x_r_enter, 0), (x_r_enter, h), (0, 255, 255), 2)

    active_lane_color = COLOR_RED if has_person else COLOR_GREEN
    labels = [
        ("LAN 0", int((x_l_enter) * 0.5)),
        ("LAN 1", x_mid),
        ("LAN 2", int((x_r_enter + w) * 0.5)),
    ]
    for idx, (text, lx) in enumerate(labels):
        color = active_lane_color if idx == current_lane else (200, 200, 200)
        cv2.putText(frame, text, (lx - 35, h - 25), cv2.FONT_HERSHEY_SIMPLEX, 0.65, color, 2)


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

    center_x_offset = 0.0
    has_calibrated_center = False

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
            hip_px = None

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

                        if not has_calibrated_center:
                            center_x_offset = raw_x - 0.5
                            has_calibrated_center = True

                        adj_x = raw_x - center_x_offset
                        smooth_x = adj_x if smooth_x is None else (alpha * adj_x + (1.0 - alpha) * smooth_x)

                        desired_lane = compute_next_lane(smooth_x, current_lane)
                        if desired_lane == candidate_lane:
                            candidate_count += 1
                        else:
                            candidate_lane = desired_lane
                            candidate_count = 1

                        if candidate_count >= STABLE_FRAMES_REQUIRED:
                            current_lane = candidate_lane

                        hip_px = (int(raw_x * w), int(raw_y * h))

            if not has_person:
                candidate_count = 0

            # Luôn gửi jump:0 vì đã bỏ tính năng nhảy
            msg = f"lane:{current_lane},jump:0".encode("utf-8")
            sock.sendto(msg, UNITY_ADDR)

            draw_lane_guides(frame, current_lane, has_person, center_x_offset)

            if has_person and hip_px is not None:
                cv2.circle(frame, hip_px, 12, COLOR_RED, -1)
                cv2.circle(frame, hip_px, 14, (255, 255, 255), 2)

            status_color = COLOR_RED if has_person else COLOR_GREEN
            status = f"Lane: {current_lane} | Person: {'OK' if has_person else 'NO'} | [C] Reset"
            cv2.putText(frame, status, (20, 40), cv2.FONT_HERSHEY_SIMPLEX, 0.75, status_color, 2)

            cv2.imshow("Webcam Tracker -> Unity", frame)

            key = cv2.waitKey(1) & 0xFF
            if key == ord("q"):
                break
            elif key == ord("c"):
                has_calibrated_center = False
                smooth_x = None
                current_lane = 1
                candidate_lane = 1
                candidate_count = 0
    finally:
        cap.release()
        cv2.destroyAllWindows()
        landmarker.close()
        sock.close()


if __name__ == "__main__":
    main()