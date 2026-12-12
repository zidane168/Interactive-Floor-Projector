python -m venv camera_env
.\camera_env\Scripts\Activate.ps1


Step
pip install opencv-python mediapipe numpy

Step
curl.exe -L "https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_lite/float16/1/pose_landmarker_lite.task" -o "pose_landmarker_lite.task"


python ar_runner_udp.py
run trong unity3d