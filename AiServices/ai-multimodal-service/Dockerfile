FROM python:3.11-slim

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    PIP_NO_CACHE_DIR=1 \
    TF_NUM_INTEROP_THREADS=1 \
    TF_NUM_INTRAOP_THREADS=1 \
    OMP_NUM_THREADS=1 \
    MKL_NUM_THREADS=1 \
    OPENBLAS_NUM_THREADS=1 \
    PREWARM_MODELS=false

RUN apt-get update && apt-get install -y --no-install-recommends \
    ffmpeg \
    libglib2.0-0 \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app

RUN pip install \
    "fastapi>=0.115.0" \
    "uvicorn[standard]>=0.32.0" \
    "pydantic>=2.9.0" \
    "pydantic-settings>=2.5.0" \
    "python-multipart>=0.0.12" \
    "httpx>=0.27.0" \
    "numpy>=1.24.0,<2.1" \
    "opencv-python-headless>=4.8.0" \
    "scipy>=1.11.0" \
    "matplotlib>=3.7.0" \
    "faster-whisper>=1.0.0" \
    "websockets>=12.0" \
    "tensorflow-cpu>=2.16.0,<2.20" \
    "tf-keras>=2.16.0,<2.20" \
    "gdown" "Pillow" "tqdm" "pandas" "requests" "fire" "Flask" "flask-cors" "gunicorn" \
 && pip install --no-deps "deepface==0.0.105"

COPY app ./app

EXPOSE 8003

CMD ["uvicorn", "app.main:app", "--host", "0.0.0.0", "--port", "8003", "--workers", "1"]
