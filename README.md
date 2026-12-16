# TravelAnim

Create travel videos on a stylized 3D globe using Unity 2021.3.2f1. This fork of [Sebastian Lague's Geographical Adventures](https://github.com/SebLague/Geographical-Adventures) replaces the game with a route editor and video exporter. The Studio implementation awaits a first Unity test.

## Run Studio

1. Open this directory as a Unity project and load `Assets/Scenes/Game.unity`. Press **Play**.
2. The bundled [Asia sample](Assets/StreamingAssets/TravelAnim/Samples/Asia.travel.json) travels from Hanoi to Koh Chang by train, plane, bus and ship. The train and bus tracks use illustrative coastal waypoints.
3. Use **Pause** and drag the timeline to inspect a shot. Choose **Files & export → New** for a blank journey. Save before replacing a project or leaving Play mode.
4. In **Journey**, enter a city, airport code, landmark or decimal coordinate pair. Choose a mode and click a result to append a stop. Each leg has its own mode, vehicle and duration. Zero seconds selects automatic timing.
5. For road legs, **Fetch road via OSRM** sends the endpoints to a public routing service. Save to cache the returned path. Alternatively paste a local GPX, KML, GeoJSON or CSV path and import it. Sea routing runs locally.
6. In **Style**, adjust the camera, timing, colours and labels. Use **Files & export** to save or open a JSON project by path. Save writes to the displayed path.

### Two journeys from Ostfildern

In **Files & export**, save your changes before opening either itinerary. Both start with the yellow Stadtbahn, travel through Vietnam and Thailand, and return from Bangkok Downtown to Bangkok Airport.

- **Asia to Oebisfelde** opens [Oebisfelde.travel.json](Assets/StreamingAssets/TravelAnim/Samples/Oebisfelde.travel.json). Continue via Dubai, Frankfurt and Wolfsburg.
- **Via Australia** opens [Australia.travel.json](Assets/StreamingAssets/TravelAnim/Samples/Australia.travel.json). Continue via Guangzhou and Hong Kong to Sydney, Brisbane and Western Australia, then return via Dubai, Frankfurt and Stuttgart. Seek to 02:50 for New Year's fireworks. Toggle **Fireworks on arrival** under any stop in Journey.

Surface routes are illustrative. Import tracks for precise geometry. Bangkok uses a single metro leg each way. Where the itinerary names a city rather than an airport, the flight generally uses the city marker. The ICE and local trains use representative models.

## Export

Install FFmpeg separately for video. Put it on PATH before launching Unity, place the executable in `Assets/StreamingAssets/TravelAnim/`, or set `TRAVELANIM_FFMPEG` to its absolute path. Project JSON cannot specify the executable.

Select landscape or portrait, 1080p or 4K, 12–120 fps, and H.264 MP4, H.265 MP4, ProRes MOV or PNG sequence. Audio is optional for video. Missing FFmpeg produces PNG frames without audio. Existing export names get a numerical suffix. Cancelled exports can leave partial files.

Use **Export journey**. A blank output folder selects `Application.persistentDataPath/Exports`. On Windows the default is `%USERPROFILE%\AppData\LocalLow\TravelAnim\TravelAnim\Exports`. Studio displays the path.

### Standalone command line

Build a desktop player with Game.unity first in Build Settings. Run the player with graphics available. Do not pass `-nographics`. From the repository root in PowerShell, for example,

```powershell
.\Build\TravelAnim.exe -batchmode --render "$PWD\Assets\StreamingAssets\TravelAnim\Samples\Asia.travel.json" --output "$PWD\Recordings"
```

The player exits after export. Check the player log for warnings, destination and fallback format.

## Docker Compose

Use Linux containers from the repository root. The first two commands run independently of Unity activation.

```powershell
docker compose run --rm --build compile
docker compose run --rm --build encoder
```

- **compile** runs the repository's setup and runtime/editor C# compilation checks using .NET 8. The image build downloads Unity reference assemblies, uGUI and TextMeshPro. This does not start Unity.
- **encoder** runs the synthetic FFmpeg test. Find the test clips under `Recordings/EncoderCheck/pipe test <id>/`.

For the actual globe, **unity** builds a Linux player and **render** runs it under Xvfb with Mesa software rendering and FFmpeg.

### Unity licence for Docker

The editor container needs a Unity Personal licence file. Manual activation (`.alf` upload) is not available for Personal licences, so use Unity Hub:

1. Sign in to Unity Hub, open **Preferences → Licenses → Add → Get a free personal license**.
2. Hub writes `C:\ProgramData\Unity\Unity_lic.ulf`. Compose mounts that folder read-only into the **unity** container. To use another folder, set `UNITY_LICENSE_DIR` (on Linux, usually `~/.local/share/unity3d/Unity`).

The licence is never copied into the repository or an image.

```powershell
docker compose run --rm unity
docker compose run --rm --build render
```

Run the second command only after a successful build. The default sample writes a video under `Recordings/`. To use another project, put it in `Assets/StreamingAssets/TravelAnim/Samples/` and run `docker compose run --rm render /samples/YourTrip.travel.json`. Any referenced files must be accessible inside the container.

The GameCI image defaults to `unityci/editor:ubuntu-2021.3.2f1-base-3`. If unavailable, set `TRAVELANIM_UNITY_IMAGE` to an image with the same editor version and Linux Mono build support. The build checks the editor version against ProjectVersion.txt. The source mounts are read-only. Unity imports a working copy, caches Library in a named volume and writes the player to `Build/Linux/`. Docker Hub lists the default tag. Container execution and graphics support still need verification.

## Preview renderer (no Unity)

`Tools/preview/run.sh` renders a project as MP4 in both orientations (3840×2160 and 1080×1920, 24 fps) with a software renderer in Docker. Use it to review routes, timing and labels while no Unity build is at hand. It does not use the Unity rendering or export code.

```powershell
bash Tools/preview/run.sh Assets/StreamingAssets/TravelAnim/Samples/Australia.travel.json
bash Tools/preview/run.sh Assets/StreamingAssets/TravelAnim/Samples/Oebisfelde.travel.json --stills 16,76 --out Recordings/stills
```

For quick iteration, `Tools/preview/preview.sh` renders 480p previews into `Recordings/preview/`: Australia in portrait (480×854) and Oebisfelde in landscape (854×480). Previews are drawn at 960×540 and shrunk slightly to 480p, about 15 times fewer pixels per frame than the full render, and use coarser imagery tiles. Extra arguments are passed on (`--stills 16,165`, `--start 160 --end 200`). Previews and full renders read the same project files and code; only size and scale differ (`--preset full|preview-landscape|preview-portrait`). Run the full render only for final videos.

Videos are written to `Recordings/<project>-<size>.mp4`. Travelled legs stay in the route colour (`style.lineColor`), and only the next leg shows ahead in half-transparent white. After the last stop the camera zooms out to an overview of the journey; the zoom leads and the straight turn starts slowly, so the flight paths stay in view (`style.overviewCenter`, `{"lat": …, "lon": …}`; default: centre of all stops), holds, then returns to the opening view while the trails fade. The last frame equals the first, so the video loops. With `style.showDistance: true` the top panel also shows the estimated distance travelled so far (great circle for flights, the drawn path otherwise). Flights name both ends by their IATA airport code ("MUC → DXB"; a city stop uses the nearest large airport from the bundled OurAirports table) and their stop cards read "City · CODE". Airport stops show their code on ground legs too ("HUI → Huế Downtown"); other stops use the place name. Vehicles in `Vehicles/vehicles.json` can repaint a palette swatch with `"recolor": [{"from": "#5E72CA", "to": "#F2F2F0"}]` (the ICE is white, the S-Bahn red); Unity and the preview renderer apply it the same way. Each leg can carry an optional `caption` that replaces the vehicle name in the panel (for example "VIP Sleeper Bus") and a `flightNumber` (also used for train numbers) shown after it (for example "AIRLINER / EK50" or "HẢI VÂN PASS / TRAIN / HĐ3"); both are also editable in the Studio. Close-ups use Sentinel-2 imagery (see below). Tiles are downloaded on the first render and kept in the Docker volume `travelanim-cache`, so later renders work offline (`--offline` fails rather than download). Remove the cache with `docker volume rm travelanim-cache`.

## Satellite imagery in close-ups

The globe's own colour maps are about 1.2 km per pixel, so they look blocky close up. Close-ups blend in **EOxCloudless 2016** (Sentinel-2 cloudless by EOX IT Services GmbH, CC BY 4.0), at up to about 10 m per pixel. The Studio and the preview renderer both download only the tiles a project needs from `tiles.maps.eox.at` and cache them. The Studio cache is `<persistentDataPath>/TileCache/s2cloudless`; override it with `--tile-cache <folder>`, or pass `--offline` to use cached tiles only. Turn the imagery off per project with `"style": {"satelliteImagery": false}`.

CC BY requires attribution wherever the imagery is shown. While imagery is visible, the video carries the credit line *Imagery: EOxCloudless 2016 by EOX IT Services GmbH, contains modified Copernicus Sentinel data 2016, CC BY 4.0*. Keep it in published videos. Only the 2016 layer is CC BY; later EOxCloudless years are non-commercial, so do not switch layers.

## Smoke tests

- In Unity, play the sample through the outro. Check the vehicle and line meet, flags stay upright, and no game HUD appears. Seek backwards, switch to portrait and try each camera. Save and reopen the project. Compare a PNG frame with the same preview time and check the exported MP4 for orientation and audio sync.
- From the repository root, `pwsh -File Tools/compile-check/encoder-test.ps1` uses FFmpeg and ffprobe to check the encoder on synthetic frames. The clips go into a new directory under Temp. This also checks TravelAnim C# syntax.
- With Bash, .NET SDK 8+, Git, curl and unzip, run `Tools/compile-check/setup.sh` once and `Tools/compile-check/run.sh editor` for C# compilation only. See [design and status](Docs/TravelAnim-Design.md).

## Credits

- Original globe, shaders, game data and flags from Sebastian Lague's Geographical Adventures. See [LICENSE](LICENSE).
- Cities and countries from [GeoNames](https://www.geonames.org/) via geonamescache, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), filtered and reformatted with some country names adjusted. Airports and additional countries from [OurAirports](https://ourairports.com/data/), public domain.
- CC0 models from Kenney (Car Kit, Train Kit, Watercraft Kit), Quaternius (LowPoly Public Transport), NuclearOsmosis (Jetliner) and drummyfish (32 low poly models). See the vehicle catalogue for individual credits.
- Close-up satellite imagery: [EOxCloudless 2016](https://cloudless.eox.at) by EOX IT Services GmbH (contains modified Copernicus Sentinel data 2016), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Downloaded on demand, not bundled.
- Optional road routing uses [OSRM](https://project-osrm.org/) and [OpenStreetMap contributors](https://www.openstreetmap.org/copyright). Include appropriate attribution when publishing routes based on that data.
