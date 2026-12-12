import os
import random
import time
import cv2
import mediapipe as mp
from mediapipe.tasks import python
from mediapipe.tasks.python import vision
import numpy as np

MODEL_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "pose_landmarker_lite.task")

# Cấu hình màn hình & làn đường (3 làn: 0 = Trái, 1 = Giữa, 2 = Phải)
WIDTH, HEIGHT = 1280, 720
LANE_CENTERS_BOTTOM = [int(WIDTH * 0.28), int(WIDTH * 0.5), int(WIDTH * 0.72)]
LANE_CENTERS_TOP = [int(WIDTH * 0.44), int(WIDTH * 0.5), int(WIDTH * 0.56)]

LEFT_HIP_IDX = 23
RIGHT_HIP_IDX = 24


class GameObject:
    def __init__(self, lane, obj_type):
        self.lane = lane          # 0, 1, 2
        self.obj_type = obj_type  # 'barrier' hoặc 'coin'
        self.z = 0.05             # Độ sâu từ 0.05 (xa) -> 1.0 (chạm người chơi)
        self.speed = 0.015        # Tốc độ lao tới

    def update(self):
        self.z += self.speed

    def get_screen_pos(self):
        x = int(LANE_CENTERS_TOP[self.lane] + (LANE_CENTERS_BOTTOM[self.lane] - LANE_CENTERS_TOP[self.lane]) * self.z)
        y = int(HEIGHT * 0.35 + (HEIGHT * 0.55) * self.z)
        scale = max(0.1, self.z)
        return x, y, scale


def draw_track(frame):
    pts_left = [(LANE_CENTERS_TOP[0] - 40, int(HEIGHT * 0.35)), (LANE_CENTERS_BOTTOM[0] - 140, HEIGHT)]
    pts_right = [(LANE_CENTERS_TOP[2] + 40, int(HEIGHT * 0.35)), (LANE_CENTERS_BOTTOM[2] + 140, HEIGHT)]
    cv2.line(frame, pts_left[0], pts_left[1], (255, 0, 255), 4)
    cv2.line(frame, pts_right[0], pts_right[1], (255, 0, 255), 4)

    for i in range(3):
        cv2.line(
            frame,
            (LANE_CENTERS_TOP[i], int(HEIGHT * 0.35)),
            (LANE_CENTERS_BOTTOM[i], HEIGHT),
            (100, 200, 255),
            1,
        )


def create_pose_landmarker():
    if not os.path.exists(MODEL_PATH):
        raise FileNotFoundError(
            f"Không tìm thấy model tại '{MODEL_PATH}'. Hãy tải pose_landmarker_lite.task đặt vào thư mục dự án."
        )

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

    cap = cv2.VideoCapture(0)
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, WIDTH)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, HEIGHT)

    objects = []
    score = 0
    game_over = False
    last_spawn = time.time()

    base_hip_y = None
    calib_samples = []
    start_time = time.time()
    frame_idx = 0

    try:
        while cap.isOpened():
            ret, frame = cap.read()
            if not ret:
                break

            frame = cv2.flip(frame, 1)
            frame = cv2.resize(frame, (WIDTH, HEIGHT))
            overlay = frame.copy()
            cv2.rectangle(overlay, (0, 0), (WIDTH, HEIGHT), (15, 10, 30), -1)
            frame = cv2.addWeighted(overlay, 0.35, frame, 0.65, 0)

            draw_track(frame)

            rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
            mp_image = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)

            # Timestamp tăng dần (ms) cho chế độ VIDEO
            frame_idx += 1
            timestamp_ms = int((time.time() - start_time) * 1000)
            if timestamp_ms <= frame_idx:
                timestamp_ms = frame_idx * 33

            result = landmarker.detect_for_video(mp_image, timestamp_ms)

            player_lane = 1
            is_jumping = False

            if result.pose_landmarks and len(result.pose_landmarks) > 0:
                landmarks = result.pose_landmarks[0]
                if len(landmarks) > RIGHT_HIP_IDX:
                    left_hip = landmarks[LEFT_HIP_IDX]
                    right_hip = landmarks[RIGHT_HIP_IDX]

                    center_x = (left_hip.x + right_hip.x) / 2
                    center_y = (left_hip.y + right_hip.y) / 2

                    if center_x < 0.42:
                        player_lane = 0
                    elif center_x > 0.58:
                        player_lane = 2
                    else:
                        player_lane = 1

                    if time.time() - start_time < 3.0:
                        calib_samples.append(center_y)
                        cv2.putText(
                            frame,
                            "DUNG THANG DE DO CHIEU CAO...",
                            (WIDTH // 2 - 260, 120),
                            cv2.FONT_HERSHEY_SIMPLEX,
                            1,
                            (0, 255, 255),
                            3,
                        )
                    else:
                        if base_hip_y is None and calib_samples:
                            base_hip_y = float(np.mean(calib_samples))
                        if base_hip_y is not None and (base_hip_y - center_y) > 0.06:
                            is_jumping = True

                    ring_color = (0, 255, 0) if is_jumping else (0, 200, 255)
                    ring_y = int(HEIGHT * 0.82) if is_jumping else int(HEIGHT * 0.90)
                    cv2.ellipse(
                        frame,
                        (LANE_CENTERS_BOTTOM[player_lane], ring_y),
                        (90, 30),
                        0,
                        0,
                        360,
                        ring_color,
                        5,
                    )
                    if is_jumping:
                        cv2.putText(
                            frame,
                            "NHAY!",
                            (LANE_CENTERS_BOTTOM[player_lane] - 50, ring_y - 45),
                            cv2.FONT_HERSHEY_SIMPLEX,
                            1.1,
                            (0, 255, 0),
                            3,
                        )

            if not game_over and (time.time() - start_time >= 3.0):
                if time.time() - last_spawn > 1.3:
                    lane = random.choice([0, 1, 2])
                    obj_type = random.choices(["barrier", "coin"], weights=[0.55, 0.45])[0]
                    objects.append(GameObject(lane, obj_type))
                    last_spawn = time.time()

                for obj in objects[:]:
                    obj.update()
                    x, y, scale = obj.get_screen_pos()

                    if obj.obj_type == "barrier":
                        w, h = int(160 * scale), int(70 * scale)
                        cv2.rectangle(frame, (x - w // 2, y - h), (x + w // 2, y), (40, 40, 240), -1)
                        cv2.rectangle(frame, (x - w // 2, y - h), (x + w // 2, y), (255, 255, 255), 3)
                    else:
                        r = int(40 * scale)
                        cv2.circle(frame, (x, y - r), r, (0, 215, 255), -1)
                        cv2.circle(frame, (x, y - r), r, (255, 255, 255), 2)

                    if 0.85 <= obj.z <= 0.98 and obj.lane == player_lane:
                        if obj.obj_type == "coin":
                            score += 10
                            objects.remove(obj)
                        elif obj.obj_type == "barrier" and not is_jumping:
                            game_over = True

                    if obj.z > 1.05 and obj in objects:
                        objects.remove(obj)

            cv2.putText(frame, f"DIEM: {score}", (40, 60), cv2.FONT_HERSHEY_SIMPLEX, 1.4, (255, 255, 255), 3)

            if game_over:
                cv2.putText(
                    frame,
                    "GAME OVER! Nhan 'R' de choi lai",
                    (WIDTH // 2 - 320, HEIGHT // 2),
                    cv2.FONT_HERSHEY_SIMPLEX,
                    1.2,
                    (0, 0, 255),
                    4,
                )

            cv2.imshow("AR Floor Runner - MVP", frame)
            key = cv2.waitKey(1) & 0xFF
            if key == ord("q"):
                break
            elif key == ord("r"):
                objects.clear()
                score = 0
                game_over = False
                base_hip_y = None
                calib_samples.clear()
                start_time = time.time()
                frame_idx = 0
    finally:
        cap.release()
        cv2.destroyAllWindows()
        landmarker.close()


if __name__ == "__main__":
    main()