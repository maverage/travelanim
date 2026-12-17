FROM debian:bookworm-slim
RUN apt-get update && apt-get install -y --no-install-recommends \
    ffmpeg xvfb xauth libgl1-mesa-dri libgl1 libglu1-mesa libxcursor1 libxrandr2 \
    libxi6 libxinerama1 libxss1 libgtk-3-0 libasound2 ca-certificates fonts-liberation \
    && rm -rf /var/lib/apt/lists/*
ENV LIBGL_ALWAYS_SOFTWARE=1
COPY render.sh /render.sh
ENTRYPOINT ["/bin/bash", "/render.sh"]
