# Preview renderer for TravelAnim projects (no Unity needed).
# Build and run through Tools/preview/run.sh or `docker compose run --rm preview`.
FROM python:3.12.8-slim-bookworm
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg fonts-liberation2 \
    && rm -rf /var/lib/apt/lists/*
RUN pip install --no-cache-dir numpy==2.2.1 opencv-python-headless==4.10.0.84 pillow==11.0.0
RUN useradd --create-home --uid 1000 render \
    && mkdir -p /repo/Cache && chown render:render /repo/Cache
USER render
WORKDIR /repo
ENV PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1
ENTRYPOINT ["python", "-I", "/repo/Tools/preview/render.py"]
