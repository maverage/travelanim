FROM mcr.microsoft.com/dotnet/sdk:8.0-bookworm-slim AS tools
WORKDIR /src
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1

FROM tools AS compile
RUN apt-get update && apt-get install -y --no-install-recommends git curl unzip && rm -rf /var/lib/apt/lists/*
ENV TA_REFS=/opt/travelanim-refs TA_REPO=/src
COPY setup.sh Tools/compile-check/
COPY patches Tools/compile-check/patches/
RUN bash Tools/compile-check/setup.sh
COPY . Tools/compile-check/
CMD ["bash", "Tools/compile-check/run.sh", "editor"]

FROM tools AS encoder
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg && rm -rf /var/lib/apt/lists/* && pwsh -Version
COPY encoder-test.ps1 Tools/compile-check/
CMD ["pwsh", "-NoProfile", "-File", "Tools/compile-check/encoder-test.ps1"]
