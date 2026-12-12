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


def main():
    landmarker = create_pose_landmarker()
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)

    cap = cv2.VideoCapture(0)
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)

    base_hip_y = None
    calib_samples = []
    start_time = time.time()
    frame_idx = 0

    smooth_hip_y = None
    alpha = 0.25          # Hệ số làm mượt (0.1 - 0.4)
    jump_threshold = 0.11 # Ngưỡng bật nhảy (tăng/giảm tùy độ cao nhảy thực tế)

    try:
        while cap.isOpened():
            ret, frame = cap.read()
            if not ret:
                break

            frame = cv2.flip(frame, 1)
            rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
            mp_image = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)

            frame_idx += 1
            timestamp_ms = max(frame_idx * 33, int((time.time() - start_time) * 1000))
            result = landmarker.detect_for_video(mp_image, timestamp_ms)

            lane = 1
            is_jumping = False
            diff_val = 0.0

            if result.pose_landmarks and len(result.pose_landmarks) > 0:
                landmarks = result.pose_landmarks[0]
                if len(landmarks) > RIGHT_HIP_IDX:
                    # Sửa từ landmarker[...] -> landmarks[...]
                    left_hip = landmarks[LEFT_HIP_IDX]
                    right_hip = landmarks[RIGHT_HIP_IDX]

                    left_vis = getattr(left_hip, "visibility", 1.0)
                    right_vis = getattr(right_hip, "visibility", 1.0)

                    if left_vis >= 0.5 and right_vis >= 0.5:
                        raw_x = (left_hip.x + right_hip.x) / 2.0
                        raw_y = (left_hip.y + right_hip.y) / 2.0

                        if smooth_hip_y is None:
                            smooth_hip_y = raw_y
                        else:
                            smooth_hip_y = alpha * raw_y + (1.0 - alpha) * smooth_hip_y

                        if raw_x < 0.42:
                            lane = 0
                        elif raw_x > 0.58:
                            lane = 2
                        else:
                            lane = 1

                        elapsed = time.time() - start_time
                        if elapsed < 3.0:
                            # Bỏ 10 frame đầu để tránh frame nhiễu lúc mới mở cam
                            if frame_idx > 10:
                                calib_samples.append(smooth_hip_y)
                            cv2.putText(
                                frame,
                                "DUNG THANG DO CHIEU CAO...",
                                (20, 40),
                                cv2.FONT_HERSHEY_SIMPLEX,
                                0.7,
                                (0, 255, 255),
                                2,
                            )
                        else:
                            if base_hip_y is None:
                                if calib_samples:
                                    base_hip_y = float(np.median(calib_samples))
                                else:
                                    base_hip_y = smooth_hip_y

                            # Trục Y hướng xuống: nhảy lên => smooth_hip_y nhỏ hơn base_hip_y => diff_val > 0
                            diff_val = base_hip_y - smooth_hip_y
                            is_jumping = diff_val > jump_threshold

            # Gửi trạng thái sang Unity qua UDP port 5055
            msg = f"lane:{lane},jump:{1 if is_jumping else 0}".encode("utf-8")
            sock.sendto(msg, UNITY_ADDR)

            status = f"Lane: {lane} | Jump: {is_jumping} | diff: {diff_val:+.3f}"
            cv2.putText(frame, status, (20, 80), cv2.FONT_HERSHEY_SIMPLEX, 0.7, (0, 255, 0), 2)

            cv2.imshow("Webcam Tracker -> Unity", frame)

            key = cv2.waitKey(1) & 0xFF
            if key == ord("q"):
                break
            elif key == ord("c"):
                # Bấm C để đo lại chiều cao đứng chuẩn
                base_hip_y = None
                calib_samples.clear()
                start_time = time.time()
    finally:
        cap.release()
        cv2.destroyAllWindows()
        landmarker.close()
        sock.close()


if __name__ == "__main__":
    main()