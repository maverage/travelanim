"""Software preview renderer for TravelAnim projects.

Renders a project to MP4 without Unity, so routes, timing and labels can be
reviewed while the Unity build is unavailable. It does not exercise the Unity
rendering or export pipeline, and its look only approximates the Studio.

The globe uses the game's colour, mask and height maps (about 2.4 km per
pixel). Close-ups blend in Sentinel-2 cloudless 2016 imagery (about 10 m per
pixel) that is downloaded once into the tile cache; see tiles.py.

Outputs (--preset): full = landscape 3840x2160 and portrait 1080x1920 (drawn
at 2x and downscaled); preview-landscape = 854x480 and preview-portrait =
480x854 (drawn at 960x540), for quick iteration. All presets read the same project file, so
features stay in sync; only size and scale differ. The journey ends with an overview (project "style.overviewCenter"
lat/lon, else the centre of all stops), then returns to the opening view
with the trails fading, so the last frame equals the first.

Usage (inside the container, from the repository root):
  render.py PROJECT.travel.json [--fps 60] [--jobs 2] [--out Recordings]
            [--stills 12.5,80] [--start S --end S] [--offline]
            [--preset full|preview-landscape|preview-portrait]
"""
import argparse
import hashlib
import json
import math
import os
import subprocess
import sys
import time
from concurrent.futures import ProcessPoolExecutor, as_completed
from concurrent.futures.process import BrokenProcessPool
from multiprocessing import get_context
from pathlib import Path

import cv2 as cv
import numpy as np
from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import tiles  # noqa: E402

Image.MAX_IMAGE_PIXELS = None
cv.setNumThreads(2)

DATA = Path('Assets/Data')
ROOT = Path('Assets/StreamingAssets/TravelAnim')
CACHE = Path('Cache')
FONT = '/usr/share/fonts/truetype/liberation2/LiberationSans-Bold.ttf'
CREDIT = ('Imagery: EOxCloudless 2016 by EOX IT Services GmbH, contains modified '
          'Copernicus Sentinel data 2016, CC BY 4.0')
BASE_W, BASE_H = 16384, 8192   # base atlas, equivalent to imagery level 5
BASE_LEVEL = 5
MAX_TILES = 700                # imagery tiles per view before the level drops
MAX_SIDE = 110                 # mosaic tiles per side: OpenCV remap needs < 32767 px
MAX_MOSAIC = 1800              # tiles in one (grown) mosaic, to bound worker memory

# Preview-only captions; the Studio has no caption field yet.
# ---------------------------------------------------------------- base atlas
def ocean_colour(d):
    """The globe's stylised ocean for a sea distance d in base texels."""
    d = np.maximum(d, 0)[..., None]
    return (np.array([14, 64, 100], np.float32) + np.array([26, 103, 87], np.float32) * np.exp(-d / 28)
            + np.array([8, 19, 25], np.float32) * np.exp(-d / 170))


def build_base():
    """Graded colour atlas and signed coast distance from the game's maps (cached)."""
    folder = CACHE / 'preview'
    colour, distance = folder / 'base-v2.png', folder / 'coast-signed-v2.png'
    if colour.exists() and distance.exists():
        signed = (cv.imread(str(distance), cv.IMREAD_UNCHANGED).astype(np.float32) - 32768) / 16
        return cv.imread(str(colour))[:, :, ::-1].copy(), signed
    print('building base atlas (once)', flush=True)
    folder.mkdir(parents=True, exist_ok=True)
    out = np.zeros((BASE_H, BASE_W, 3), np.uint8)
    mask = np.asarray(Image.open(DATA / 'Mask/Mask 16x8 (thin edges).png'))
    if mask.ndim == 3:
        mask = mask[:, :, 0]
    height = np.asarray(Image.open(DATA / 'Height/Topo Custom3 16x8.png'))
    if height.ndim == 3:
        height = height[:, :, 0]
    land = (mask > 0).astype(np.uint8)
    # Signed distance to the coast in base texels: positive at sea, negative on land.
    signed = (cv.distanceTransform(1 - land, cv.DIST_L2, cv.DIST_MASK_PRECISE)
              - cv.distanceTransform(land, cv.DIST_L2, cv.DIST_MASK_PRECISE))
    signed = cv.GaussianBlur(signed, (0, 0), 1.2)
    for side, x0 in [('West', 0), ('East', BASE_W // 2)]:
        image = Image.open(DATA / 'World Tiles' / ('Colour %s.jpg' % side))
        image.draft('RGB', (8000, 8000))  # DCT scaling to 8192 x 8192
        a = np.asarray(image.convert('RGB'))
        assert a.shape[:2] == (BASE_H, BASE_W // 2), a.shape
        for y in range(0, BASE_H, 1024):
            y0, y1 = max(0, y - 8), min(BASE_H, y + 1032)
            m = land[y0:y1, x0:x0 + BASE_W // 2, None] > 0
            h = height[y0:y1, x0:x0 + BASE_W // 2].astype(np.float32)
            shade = np.clip((cv.Sobel(h, 5, 1, 0) + cv.Sobel(h, 5, 0, 1)) * .000043, -.25, .25)[..., None] + 1
            ground = (a[y0:y1].astype(np.float32) * np.array([1.22, 1.27, 1.05], np.float32)
                      + np.array([34, 59, 46], np.float32)) * shade
            ocean = ocean_colour(signed[y0:y1, x0:x0 + BASE_W // 2])
            block = np.clip(np.where(m, ground, ocean), 0, 255)
            out[y:y + 1024, x0:x0 + BASE_W // 2] = block[y - y0:y - y0 + 1024]
    cv.imwrite(str(colour), out[:, :, ::-1])
    cv.imwrite(str(distance), np.clip(np.round(signed * 16 + 32768), 0, 65535).astype(np.uint16))
    return out, signed


def grade_imagery(image, signed):
    """Sentinel-2 colours graded towards the base map; sea uses the globe's ocean.

    signed is the coast distance (base texels) on the mosaic grid. Water is
    told from land by colour (sea is bluer than green land) near the coast,
    and is always sea a few texels offshore, so the coastline comes from the
    imagery while the ocean colours match the globe.
    """
    a = image.astype(np.float32)
    grey = a.mean(axis=2, keepdims=True)
    land = grey + (a - grey) * 1.25
    land = land * np.array([1.18, 1.22, 1.02], np.float32) + np.array([22, 36, 26], np.float32)
    lum = grey[:, :, 0]
    bluish = np.clip((a[:, :, 2] - a[:, :, 1] + 3) / 8, 0, 1)
    # Water, even muddy water, is smooth; fields, towns and forest are not.
    mean = cv.GaussianBlur(lum, (0, 0), 3)
    texture = np.sqrt(np.maximum(cv.GaussianBlur(lum * lum, (0, 0), 3) - mean * mean, 0))
    smooth_ = np.clip((7 - texture) / 4, 0, 1)
    dark = np.clip((150 - mean) / 40, 0, 1)
    # Forest can be smooth too, but it is clearly greener than blue.
    not_green = np.clip((a[:, :, 2] - a[:, :, 1] + 7) / 4, 0, 1)
    water = np.clip(bluish + smooth_ * not_green, 0, 1) * smooth_ ** .5 * dark * np.clip((signed + 3) / 2, 0, 1)
    # Offshore is sea unless the imagery clearly shows land: small islands
    # (Rottnest) are missing from the game's mask.
    # Grey-blue sea with sun glint and cloud specks (off northern Taiwan) is
    # textured and bright too, but its surroundings are bluish (G < B), where
    # land, sand and plants are not: there only the green evidence counts.
    cloud = np.clip((1 - cv.GaussianBlur(a[:, :, 1] - a[:, :, 2], (0, 0), 4)) / 6, 0, 1)
    land_evidence = np.maximum.reduce([np.maximum(np.clip((texture - 9) / 4, 0, 1), np.clip((mean - 125) / 30, 0, 1)) * (1 - cloud),
                                       np.clip((a[:, :, 1] - a[:, :, 2] - 8) / 6, 0, 1)])
    land_evidence = cv.dilate(land_evidence, np.ones((5, 5), np.uint8))
    water = np.maximum(water, np.clip((signed - 1) / 5, 0, 1) * (1 - land_evidence))
    water = cv.GaussianBlur(water, (0, 0), 2.5)[..., None]
    ripple = np.clip((lum + 1) / (cv.GaussianBlur(lum, (0, 0), 6) + 1), .96, 1.04)[..., None]
    sea = ocean_colour(signed) * ripple
    return np.clip(land * (1 - water) + sea * water, 0, 255).astype(np.uint8)


# ------------------------------------------------------------------- project
def norm(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-10)


def xyz(s):
    lat, lon = np.radians([s['lat'], s['lon']])
    return np.array([np.sin(lon) * np.cos(lat), np.sin(lat), -np.cos(lon) * np.cos(lat)])


def smooth(x):
    x = min(1, max(0, x))
    return x * x * (3 - 2 * x)


def mix(a, b, x):
    return a + (b - a) * x


def ease(t):
    return t * t / .2952 if t < .18 else 1 - (1 - t) ** 2 / .2952 if t > .82 else (t - .09) / .82


def recolour(tex, rules):
    """Repaint palette swatches: each rule {"from", "to"} floods the gradient swatch
    that contains the "from" colour and shades "to" like the original (same as Unity)."""
    if not rules:
        return tex
    rgb = (tex * 255).astype(np.float32)
    out = rgb.copy()
    h, w, _ = rgb.shape
    for rule in rules:
        src, dst = np.array(hex_rgb(rule['from']), np.float32), np.array(hex_rgb(rule['to']), np.float32)
        seed = np.max(np.abs(rgb - src), axis=2) <= 3
        mask = seed.copy()
        step_x = np.max(np.abs(np.diff(rgb, axis=1)), axis=2) <= 6
        step_y = np.max(np.abs(np.diff(rgb, axis=0)), axis=2) <= 6
        while True:
            grow = mask.copy()
            grow[:, 1:] |= mask[:, :-1] & step_x
            grow[:, :-1] |= mask[:, 1:] & step_x
            grow[1:] |= mask[:-1] & step_y
            grow[:-1] |= mask[1:] & step_y
            if (grow == mask).all():
                break
            mask = grow
        lum = lambda c: c @ np.array([.299, .587, .114], np.float32)  # noqa: E731
        shade = np.clip(lum(rgb[mask]) / max(1.0, float(lum(src))), 0, 1.4)
        out[mask] = np.clip(dst[None] * shade[:, None], 0, 255)
    return out / 255


def load_obj(folder, mid, rules=()):
    """Faces and flat colours of a pre-normalised OBJ vehicle model."""
    mats, cur = {}, None
    for line in open(os.path.join(folder, mid + '.mtl'), encoding='utf8'):
        p = line.split()
        if not p:
            continue
        if p[0] == 'newmtl':
            cur = p[1]
            mats[cur] = [1, 1, 1, None]
        elif p[0] == 'Kd':
            mats[cur][:3] = map(float, p[1:4])
        elif p[0] == 'map_Kd':
            mats[cur][3] = recolour(np.asarray(Image.open(os.path.join(folder, p[1])).convert('RGB')) / 255.0, rules)
    v, vt, faces, colours = [], [], [], []
    for line in open(os.path.join(folder, mid + '.obj'), encoding='utf8'):
        p = line.split()
        if not p:
            continue
        if p[0] == 'v':
            v.append(list(map(float, p[1:4])))
        elif p[0] == 'vt':
            vt.append(list(map(float, p[1:3])))
        elif p[0] == 'usemtl':
            cur = p[1]
        elif p[0] == 'f':
            idx = [t.split('/') for t in p[1:]]
            vi = [int(t[0]) - 1 for t in idx]
            ti = [int(t[1]) - 1 if len(t) > 1 and t[1] else -1 for t in idx]
            m = mats.get(cur, [.7, .7, .7, None])
            for k in range(1, len(vi) - 1):
                c = np.array(m[:3])
                if m[3] is not None and ti[0] >= 0:
                    uv = np.mean([vt[i] for i in (ti[0], ti[k], ti[k + 1])], axis=0)
                    tex = m[3]
                    h, w, _ = tex.shape
                    c = c * tex[int((1 - uv[1] % 1) * (h - 1)), int((uv[0] % 1) * (w - 1))]
                faces.append((vi[0], vi[k], vi[k + 1]))
                colours.append(c)
    return np.array(v), np.array(faces), np.array(colours)


def load_airports():
    """IATA code -> (name, lat, lon, size) from the bundled OurAirports table."""
    table = {}
    for line in open(ROOT / 'Data/airports.tsv', encoding='utf8'):
        if line.startswith('#'):
            continue
        f = line.rstrip('\n').split('\t')
        if len(f) >= 8 and f[0]:
            table[f[0]] = (f[2], float(f[5]), float(f[6]), f[7])
    return table


def hex_rgb(value):
    value = value.lstrip('#')
    return tuple(int(value[k:k + 2], 16) for k in (0, 2, 4))


def fit_distance(centre, points, R, half_angle=19):
    """Camera height above the centre that shows every stop on the near side."""
    tan = math.tan(math.radians(half_angle))
    lo, hi = 20.0, 280.0
    for _ in range(40):
        d = (lo + hi) / 2
        D = R + d
        theta = np.arccos(np.clip(points @ centre, -1, 1))
        near = np.cos(theta) > R / D
        alpha = R * np.sin(theta[near]) / (D - R * np.cos(theta[near]))
        lo, hi = (d, hi) if (alpha > tan).any() else (lo, d)
    return hi


class Project:
    R = 150

    def __init__(self, path):
        project = json.load(open(path, encoding='utf8'))
        self.json = project
        self.fps = int((project.get('export') or {}).get('fps') or 60)
        self.name = Path(path).name.split('.')[0]
        self.stops = stops = project['stops']
        self.points = np.array([xyz(s) for s in stops])
        R = self.R
        self.legs = []
        for i, leg in enumerate(project['legs']):
            pts = np.array([xyz(s) for s in leg['path']]) if leg.get('path') else self.points[i:i + 2]
            dist = np.r_[0, np.cumsum(np.linalg.norm(np.diff(pts, axis=0), axis=1))]
            length = dist[-1] * R
            q = np.linspace(0, 1, 420)
            units = norm(np.array([np.interp(q * dist[-1], dist, col) for col in pts.T]).T)
            for _ in range(3):  # round the illustrative waypoints
                units = norm(cv.GaussianBlur(units, (1, 25), 5, borderType=cv.BORDER_REPLICATE))
                units[0], units[-1] = pts[0], pts[-1]
            path = units * (R + (.2 * length if leg['mode'] == 'Plane' else 0) * np.sin(q * np.pi))[:, None]
            self.legs.append((path, length))
        catalogue = {v['id']: v for v in json.load(open(ROOT / 'Vehicles/vehicles.json', encoding='utf8'))['vehicles']}
        self.vehicles = [catalogue[leg['vehicleId']] for leg in project['legs']]
        folder = str(ROOT / 'Vehicles')
        # Keyed by vehicle id and model: a vehicle's "recolor" rules repaint its palette.
        self.models = {(v['id'], x['model']): load_obj(folder, x['model'], v.get('recolor') or ())
                       for v in self.vehicles for x in v['parts']}
        self.flags = [Image.open(ROOT / 'Flags' / (s['countryCode'].lower() + '.png')).convert('RGB').resize((63, 42))
                      for s in stops]
        self.dur = [leg['duration'] for leg in project['legs']]
        self.stay = [s.get('stayDuration', 1.25) for s in stops]
        self.arr = [3]
        for j, x in enumerate(self.dur):
            self.arr.append(self.arr[-1] + self.stay[j] + x)
        style = project.get('style', {})
        self.modes = [leg['mode'] for leg in project['legs']]
        # Optional per leg: "caption" replaces the vehicle name, "flightNumber" is shown after it.
        self.captions = [(leg.get('caption') or '', leg.get('flightNumber') or '') for leg in project['legs']]
        self.show_km = bool(style.get('showDistance'))
        # Leg lengths in km (great circle for flights, the drawn path otherwise).
        km = [length / R * 6371.0 for _, length in self.legs]
        self.km_before = np.r_[0, np.cumsum(km)]
        self.km = km
        airports = load_airports()
        self.airport = []  # IATA code per stop (nearest large airport for city stops)
        for st in stops:
            code = st.get('code') or ''
            if code not in airports:
                code, best = None, None
                for iata, (name, la, lo, size) in airports.items():
                    if size not in 'LM':
                        continue
                    d = math.acos(min(1.0, float(xyz(st) @ xyz({'lat': la, 'lon': lo})))) * 6371
                    rank = (size != 'L', d)  # prefer the large airport (Guangzhou: Baiyun, not Foshan)
                    if d < 60 and (best is None or rank < best):
                        best, code = rank, iata
            self.airport.append(code)
        self.line = hex_rgb(style.get('lineColor') or '#D7262B')
        # Outro: zoom out to the overview, hold, return to the opening view.
        self.end = self.arr[-1] + self.stay[-1]
        self.out_a, self.out_hold, self.out_b = 8.0, 2.0, 6.6
        self.total = self.end + self.out_a + self.out_hold + self.out_b
        overview = style.get('overviewCenter')
        self.overview = xyz(overview) if overview else norm(self.points.mean(axis=0))
        self.overview_dist = fit_distance(self.overview, self.points, R)
        zoom = [min(33, max(1.65, length * 1.25)) for _, length in self.legs]
        n = len(self.legs)
        self.distances = [zoom[0]] + [max(.8, min(zoom[j - 1], zoom[j])) for j in range(1, n)] + [zoom[-1]]

    def flight(self, k, leg):
        return 0 <= leg < len(self.modes) and self.modes[leg] == 'Plane' and bool(self.airport[k])

    def place(self, k, leg):
        """Stop name in the context of a leg: the airport code for flights and airport stops, else the place name."""
        s = self.stops[k]
        if self.flight(k, leg) or (s.get('code') and self.airport[k]):
            return self.airport[k]
        return s['name'] if s.get('code') else (s.get('labelTitle') or s['name'])

    def card(self, k, leg):
        """Stop card title: "City · CODE" when reached or left by plane."""
        s = self.stops[k]
        if s.get('code') and s.get('labelTitle'):
            return s['labelTitle']
        if self.flight(k, leg):
            return s['name'].replace(' Airport', '') + ' · ' + self.airport[k]
        return self.place(k, leg)

    def position(self, i, p):
        path = self.legs[i][0]
        k = np.clip(p, 0, 1) * (len(path) - 1)
        j = min(int(k), len(path) - 2)
        return mix(path[j], path[j + 1], k - j)


# -------------------------------------------------------------------- camera
def set_scale(scale):
    """Draw the 1920 px design square at 1920*scale px (2 for 4K, 0.5 for 480p previews)."""
    global S, W, H, F, C, STEP, XX, YY, RAYSQ
    S = scale
    W = H = int(1920 * S)
    F = S * 1080 / 2 / math.tan(math.radians(21.5))
    C = np.array([W / 2, H / 2])
    STEP = int(8 * S)
    yy, xx = np.mgrid[0:H:STEP, 0:W:STEP].astype(np.float64)
    XX = (xx + STEP / 2 - W / 2) / F
    YY = (H / 2 - yy - STEP / 2) / F
    RAYSQ = 1 + XX * XX + YY * YY


def px(v):
    """A length of the 1920 px design in output pixels."""
    return int(round(v * S))


set_scale(2)


def occluded(points, eye, R):
    """True where the globe hides a point from the eye (flight arcs above the
    horizon stay visible; ground points just past the limb are hidden)."""
    d = points - eye
    a = np.einsum('ij,ij->i', d, d)
    b = d @ eye
    c = eye @ eye - (R * .998) ** 2
    disc = b * b - a * c
    s1 = (-b - np.sqrt(np.maximum(disc, 0))) / np.maximum(a, 1e-9)
    return (disc > 0) & (s1 > 0) & (s1 < 1)


class View:
    pass


def journey_state(P, t):
    """Camera state during the journey: leg, progress and shot parameters."""
    legs, arr, stay, dur = P.legs, P.arr, P.stay, P.dur
    i = max(0, min(len(legs) - 1, sum(t >= a for a in arr) - 1))
    u = min(1, max(0, (t - arr[i] - stay[i]) / dur[i]))
    p = ease(u)
    focus = P.position(i, p)
    wide = 1 - smooth(t / 3) if t < 3 else 0
    radius = np.linalg.norm(focus)
    turn = .085 * np.sin(t * .58) * (1 - wide)
    span = legs[i][1]
    pull = smooth(span / 2.5) * np.sin(p * np.pi) ** 2
    base = np.exp(mix(np.log(P.distances[i]), np.log(P.distances[i + 1]), smooth(u)))
    dist = base + min(100, span * .94) * pull
    dist = np.exp(mix(np.log(dist), np.log(32), wide))
    angle = (24 + 7 * pull) * (1 - wide) * min(1, 15 / dist)
    return dict(i=i, u=u, p=p, wide=wide, up=focus / radius, radius=radius, dist=dist, angle=angle, turn=turn)


def slerp(a, b, x):
    a, b = norm(a), norm(b)
    w = math.acos(min(1.0, max(-1.0, float(a @ b))))
    if w < 1e-6:
        return b
    return (math.sin((1 - x) * w) * a + math.sin(x * w) * b) / math.sin(w)


def blend_state(a, b, move, zoom):
    out = dict(a)
    out.update(up=slerp(a['up'], b['up'], move), radius=mix(a['radius'], b['radius'], move),
               dist=math.exp(mix(math.log(a['dist']), math.log(b['dist']), zoom)),
               angle=mix(a['angle'], b['angle'], zoom), turn=mix(a['turn'], b['turn'], move))
    return out


def state(P, t):
    if t < P.end:
        return journey_state(P, t)
    end, start = journey_state(P, P.end), journey_state(P, 0)
    over = dict(end, up=P.overview, radius=P.R, dist=P.overview_dist, angle=0.0, turn=0.0)
    a = t - P.end
    if a < P.out_a:
        # The zoom leads, so the flight paths stay in view; the straight turn to the
        # overview starts slowly and catches up once the globe is small.
        move = smooth((a - .8) / (P.out_a - .8)) ** 1.8
        return blend_state(end, over, move, smooth(a / (P.out_a * .6)))
    b = a - P.out_a - P.out_hold
    if b < 0:
        return over
    # Turn back first, then zoom in to the opening view. The camera arrives
    # OUT_REST seconds early and holds still, so the closing blend into the
    # opening frame only fades in the panel and markers (no double image).
    land = P.out_b - OUT_REST
    back = blend_state(over, start, smooth(b / (land - 1.2)), smooth((b - 1.0) / (land - 1.0)))
    return dict(back, i=end['i'], u=1, p=1)


OUT_REST = .8  # seconds the camera rests on the opening view before the loop point


STEADY_STEP, STEADY_HOLD = .25, 6  # imagery must be wanted for 2 x 6 x 0.25 s to show


def raw_weight(P, t):
    """Imagery weight the view at time t asks for on its own (cached per grid time)."""
    cache = P.__dict__.setdefault('raw_weights', {})
    if t not in cache:
        req = camera(P, t, steady=False).request
        cache[t] = req[1] if req else 0.0
    return cache[t]


def eroded_weight(P, n):
    """Lowest raw weight within STEADY_HOLD grid steps of grid point n (cached)."""
    cache = P.__dict__.setdefault('eroded_weights', {})
    if n not in cache:
        cache[n] = min(raw_weight(P, j * STEADY_STEP) for j in range(n - STEADY_HOLD, n + STEADY_HOLD + 1))
    return cache[n]


def steady_weight(P, t):
    """Imagery weight that ignores short bursts.

    During flights and fast zooms a view can ask for imagery for a second
    before the ground is out of view again, which flashes the imagery colours.
    A morphological opening on a fixed grid (so parallel chunks agree) removes
    bursts shorter than 2 x 1.5 s: the lowest weight within 1.5 s either side,
    then the highest of those within 1.5 s either side. Longer stretches keep
    their full weight up to their edges, so the imagery stays sharp until a
    take-off zoom starts and is back as soon as a landing zoom ends."""
    k = math.floor(t / STEADY_STEP)
    e = [max(eroded_weight(P, j) for j in range(n - STEADY_HOLD, n + STEADY_HOLD + 1)) for n in (k, k + 1)]
    x = t / STEADY_STEP - k
    return e[0] * (1 - x) + e[1] * x


def camera(P, t, steady=True):
    v = View()
    R = P.R
    st = state(P, t)
    i, u, p, wide, up, radius, dist = (st[k] for k in ('i', 'u', 'p', 'wide', 'up', 'radius', 'dist'))
    up = norm(up)
    east = norm(np.cross(up, [0, 1, 0]))
    north = np.cross(east, up)
    turn = st['turn']
    right = east * np.cos(turn) - north * np.sin(turn)
    north = norm(np.cross(right, up))
    angle = np.radians(st['angle'])
    back = up * np.cos(angle) - north * np.sin(angle)
    viewup = up * np.sin(angle) + north * np.cos(angle)
    eye = up * radius + back * dist
    ray = XX[:, :, None] * right + YY[:, :, None] * viewup - back
    b = ray @ eye
    det = b * b - RAYSQ * (eye @ eye - R * R)
    world = eye + ray * ((-b - np.sqrt(np.maximum(0, det))) / RAYSQ)[:, :, None]
    v.__dict__.update(i=i, u=u, p=p, wide=wide, up=up, right=right, north=north, back=back,
                      viewup=viewup, eye=eye, dist=dist, det=det, world=world)
    v.lat = np.degrees(np.arcsin(np.clip(world[:, :, 1] / R, -1, 1)))
    v.lon = np.degrees(np.arctan2(world[:, :, 0], -world[:, :, 2]))
    v.request = imagery_request(v)
    if steady and v.request:
        z, weight, box = v.request
        weight = min(weight, steady_weight(P, t))
        v.request = (z, weight, box) if weight > .005 else None
    return v


def imagery_request(v):
    """Imagery level, blend weight and lat/lon box for a view, or None."""
    hit = v.det > 0
    # Footprint of one output pixel in the middle of the picture.
    c = slice(W // STEP // 2 - 3, W // STEP // 2 + 4)
    if not hit[c, c].all():
        return None
    lat, lon = v.lat[c, c], v.lon[c, c]
    lon = (lon - lon[3, 3] + 180) % 360 - 180
    coslat = np.cos(np.radians(lat))
    dx = np.hypot(np.diff(lat, axis=1), np.diff(lon, axis=1) * coslat[:, 1:])
    dy = np.hypot(np.diff(lat, axis=0), np.diff(lon, axis=0) * coslat[1:])
    degpp = float(np.median(np.r_[dx.ravel(), dy.ravel()])) / STEP
    # cos(lat) also shrinks imagery texels in x, so compare in latitude units.
    need = math.log2(180 / (tiles.TILE * degpp))
    weight = min(1.0, max(0.0, (need - BASE_LEVEL - .4) / 1.0))
    if weight <= 0:
        return None
    z = int(min(tiles.MAX_LEVEL, max(BASE_LEVEL + 1, math.ceil(need - .25))))
    # Box of the visible ground (only the 1080 px square both outputs share
    # needs full detail, but the crops differ, so take the whole square).
    lat, lon = v.lat[hit], v.lon[hit]
    lonc = v.lon[W // STEP // 2, W // STEP // 2]
    lon = (lon - lonc + 180) % 360 - 180 + lonc
    box = (float(lat.min()), float(lat.max()), float(lon.min()), float(lon.max()))
    while z > BASE_LEVEL + 1 and not mosaic_fits(z, box):
        z -= 1
    # Views towards the horizon can still see a huge box: keep the part around the
    # middle of the picture; the far ground falls back to the base map.
    latc = float(v.lat[W // STEP // 2, W // STEP // 2])
    while not mosaic_fits(z, box):
        box = (latc + (box[0] - latc) * .8, latc + (box[1] - latc) * .8,
               lonc + (box[2] - lonc) * .8, lonc + (box[3] - lonc) * .8)
    return z, weight, box


def mosaic_fits(z, box):
    """True if the view's tiles and the mosaic built around them stay in bounds."""
    if len(tiles.tiles_for(z, *box)) > MAX_TILES:
        return False
    lat0, lat1, lon0, lon1 = grow(box)
    d = tiles.tile_degrees(z)
    rows, cols = (lat1 - lat0) / d + 2, (lon1 - lon0) / d + 2
    return max(rows, cols) <= MAX_SIDE and rows * cols <= MAX_MOSAIC


def grow(box, margin=.35):
    lat0, lat1, lon0, lon1 = box
    dl, dn = (lat1 - lat0) * margin + .01, (lon1 - lon0) * margin + .01
    return max(-89.9, lat0 - dl), min(89.9, lat1 + dl), lon0 - dn, lon1 + dn


def remove_haze(graded, image, base):
    """Base map in place of cloud and haze left in the imagery.

    The 2016 mosaic still has some cloud: a band along one satellite pass over
    Ireland, whole washed-out tiles over southern China. Broad patches that are
    pale, grey and much brighter than the base map there are replaced by the
    base map, which has its own snow, so mountains keep theirs. Worked out at a
    quarter of the size: only broad patches count, and memory stays low."""
    h, w = graded.shape[:2]
    small = (max(1, w // 4), max(1, h // 4))
    a = cv.GaussianBlur(cv.resize(image, small, interpolation=cv.INTER_AREA).astype(np.float32), (0, 0), 1.5)
    g = cv.GaussianBlur(cv.resize(graded, small, interpolation=cv.INTER_AREA).astype(np.float32), (0, 0), 1.5)
    b = cv.GaussianBlur(cv.resize(base, small, interpolation=cv.INTER_AREA).astype(np.float32), (0, 0), 1.5)
    grey = np.clip((40 - (a.max(axis=2) - a.min(axis=2))) / 15, 0, 1)
    brighter = np.clip((g.mean(axis=2) - b.mean(axis=2) - 35) / 25, 0, 1)
    haze = cv.GaussianBlur(cv.dilate(grey * brighter, np.ones((5, 5), np.uint8)), (0, 0), 1.5)
    if haze.max() <= 0:
        return graded
    # The base map is darker and greener than the graded imagery: match it to
    # the clear imagery around each patch.
    clear = (1 - haze)[..., None]
    wide = max(8.0, small[0] / 12)
    seen = np.clip(cv.GaussianBlur(clear, (0, 0), wide) * 5, 0, 1)[..., None]
    ratio = (cv.GaussianBlur(g * clear, (0, 0), wide) + 1) / (cv.GaussianBlur(b * clear, (0, 0), wide) + 1)
    gain = 1 + (ratio - 1) * seen  # no clear imagery nearby: keep the base colour
    gain = cv.resize(np.clip(gain, .6, 1.6), (w, h), interpolation=cv.INTER_LINEAR)
    haze = cv.resize(haze, (w, h), interpolation=cv.INTER_LINEAR)
    haze = haze[..., None]
    # Keep the imagery's detail (fields, towns, ridges) at a lower contrast and
    # take the broad colour from the base map, so close-ups do not turn blurry.
    sigma = max(2.0, w / 400)
    graded = graded.astype(np.float32)
    detail = graded - cv.GaussianBlur(graded, (0, 0), sigma)
    broad = cv.GaussianBlur(base.astype(np.float32), (0, 0), sigma) * gain
    return np.clip(graded * (1 - haze) + (broad + detail * .6) * haze, 0, 255).astype(np.uint8)


# ------------------------------------------------------------------ renderer
class Renderer:
    def __init__(self, P, base, distance, cache):
        self.P, self.base, self.distance, self.cache = P, base, distance, cache
        self.mosaic = None
        self.graded = None
        self.bold = ImageFont.truetype(FONT, px(32))
        self.small = ImageFont.truetype(FONT, px(22))
        self.heading = ImageFont.truetype(FONT, px(36))
        self.credit = ImageFont.truetype(FONT, px(15))
        self.flags = [f.resize((px(63), px(42))) for f in P.flags]
        self.first = None
        self.fonts = {36: self.heading}

    def imagery(self, v):
        z, weight, box = v.request
        if self.mosaic is None or not self.mosaic.contains(z, *box):
            m = self.mosaic = tiles.Mosaic(self.cache, z, *grow(box))
            h, w = m.image.shape[:2]
            lat = m.lat_top - (np.arange(h, dtype=np.float32) + .5) * m.pixel_degrees
            lon = m.lon_left + (np.arange(w, dtype=np.float32) + .5) * m.pixel_degrees
            bx = ((lon + 180) % 360 / 360 * BASE_W - .5).astype(np.float32)
            by = ((90 - lat) / 180 * BASE_H - .5).astype(np.float32)
            mx, my = np.broadcast_to(bx, (h, w)).copy(), np.broadcast_to(by[:, None], (h, w)).copy()
            signed = cv.remap(self.distance, mx, my, cv.INTER_LINEAR, borderMode=cv.BORDER_WRAP)
            base = cv.remap(self.base, mx, my, cv.INTER_LINEAR, borderMode=cv.BORDER_WRAP)
            del mx, my
            self.graded = remove_haze(grade_imagery(m.image, signed), m.image, base)
        x, y = self.mosaic.pixel(v.lat, v.lon)
        valid = self.mosaic.valid
        xy = cv.resize(np.dstack((x, y)).astype(np.float32), (W, H), interpolation=cv.INTER_LINEAR)
        im = cv.remap(self.graded, xy, None, cv.INTER_LINEAR, borderMode=cv.BORDER_REPLICATE)
        ok = cv.remap(valid, xy, None, cv.INTER_LINEAR, borderMode=cv.BORDER_CONSTANT, borderValue=0)
        return im, ok, weight

    def frame(self, t):
        P, R = self.P, self.P.R
        v = camera(P, t)
        i, p, eye, back, right, viewup = v.i, v.p, v.eye, v.back, v.right, v.viewup
        legs, arr, stay, dur, stops, points = P.legs, P.arr, P.stay, P.dur, P.stops, P.points

        def project(q):
            rel = q - eye
            z = rel @ (-back)
            return C + F * (rel @ np.array([right, -viewup]).T) / np.maximum(.05, z[..., None])

        world = v.world
        x = (np.arctan2(world[:, :, 0], -world[:, :, 2]) / (2 * np.pi) + .5) * BASE_W - .5
        y = (.5 - np.arcsin(np.clip(world[:, :, 1] / R, -1, 1)) / np.pi) * BASE_H - .5
        if x.max() - x.min() > BASE_W / 2:
            # Interpolate directions before taking longitude across the date line.
            x = cv.phase(cv.resize(world[:, :, 2].astype('f'), (W, H)),
                         cv.resize(-world[:, :, 0].astype('f'), (W, H))) * (BASE_W / (2 * np.pi)) - .5
            xy = cv.merge([x, cv.resize(y.astype('f'), (W, H))])
        else:
            xy = cv.resize(np.dstack((x, y)).astype('f'), (W, H), interpolation=cv.INTER_LINEAR)
        im = cv.remap(self.base, xy, None, cv.INTER_LINEAR, borderMode=cv.BORDER_WRAP)
        if v.request:
            detail, ok, weight = self.imagery(v)
            alpha = (ok.astype(np.float32) * (weight / 255))[:, :, None]
            im = (im * (1 - alpha) + detail * alpha).astype(np.uint8)
        if v.det.min() < 0:
            sky = cv.resize(v.det.astype('float32'), (W, H)) < 0
            im[sky] = (11, 28, 46)
        # Routes: every travelled part keeps the route colour; only the
        # current leg's remainder shows ahead, in half-transparent white.
        globe = im.copy()
        outro = t >= P.end
        # Trails stay while the globe turns back and fade during the final zoom in.
        trails = 1 - smooth((t - P.end - P.out_a - P.out_hold - 2.5) / (P.out_b - OUT_REST - 2.7)) if outro else 1
        ahead = im.copy()
        upcoming = False
        # Thinner lines in wide shots, so the overview stays readable.
        thin = mix(1.0, .45, smooth((v.dist - 30) / 170))
        wide_px, core_px, ahead_px = (max(2, round(x * S * thin)) for x in (12, 8, 5))
        for j in range(0, i + 1):
            path, _ = legs[j]
            k = 419 if j < i else int(419 * p)
            vis = ((path - eye) @ (-back) > .1) & ~occluded(path, eye, R)
            if not vis.any():
                continue
            line = np.rint(project(path) * 4).astype('int32')
            def runs(lo, hi):
                r = np.flatnonzero(np.diff(np.r_[False, vis[lo:hi], False])).reshape(-1, 2) + lo
                return [line[a:b] for a, b in r if b > a + 1]
            if j == i and k < 419:
                cv.polylines(ahead, runs(k, 420), False, (255, 255, 255), ahead_px, cv.LINE_AA, 2)
                upcoming = True
            if k > 0:
                chunks = runs(0, k + 1)
                cv.polylines(im, chunks, False, (255, 255, 255), wide_px, cv.LINE_AA, 2)
                cv.polylines(im, chunks, False, P.line, core_px, cv.LINE_AA, 2)
        if upcoming:
            mask = np.any(ahead != globe, axis=2)
            im[mask] = (im[mask] * .5 + ahead[mask] * .5).astype(np.uint8)
        if not outro:
            for pt in project(points[i:i + 2] * R):
                if max(abs(pt)) < px(2500):
                    pt = tuple(pt.round().astype(int))
                    cv.circle(im, pt, px(9), (255, 255, 255), -1, cv.LINE_AA)
                    cv.circle(im, pt, px(6), P.line, -1, cv.LINE_AA)
        if trails < 1:
            im = (globe * (1 - trails) + im * trails).astype(np.uint8)
        self.vehicle(im, v, t, project)
        outputs = self.overlay(im, v, t, project)
        # While the camera rests, the picture blends into the opening frame
        # (same view, so only the panel and markers fade in): the video loops.
        fade = smooth((t - P.total + OUT_REST) / OUT_REST)
        if fade > 0:
            if self.first is None:
                self.first = self.frame(0)
            outputs = [(o * (1 - fade) + f * fade).astype(np.uint8) for o, f in zip(outputs, self.first)]
        return outputs

    def vehicle(self, im, v, t, project):
        P = self.P
        i, p, arr, stay = v.i, v.p, P.arr, P.stay
        show = smooth((t - arr[i] - stay[i] + .55) / .5) * (1 - smooth((t - arr[i + 1] + .05) / .55))
        if i > 0 and t < arr[i] + .55:
            i0, pp, show = i - 1, 1, 1 - smooth((t - arr[i] + .05) / .55)
        else:
            i0, pp = i, p
        if show <= .005:
            return
        veh = P.vehicles[i0]
        unit = v.dist / F * S * (112 if veh['mode'] == 'Train' else 177 if veh['mode'] == 'Plane' else 124) * show
        if veh['mode'] == 'Train':
            unit = min(P.legs[i0][1] * .5, unit)
        light = norm(v.up - v.right * .45 + v.north * .55)
        for car in reversed(range(min(len(veh['parts']), 3))):
            at = pp - car * unit * 1.03 / P.legs[i0][1]
            if at < 0:
                continue
            part = veh['parts'][car]
            verts, faces, colours = P.models[veh['id'], part['model']]
            if part.get('reverse'):
                verts = verts * [-1, 1, -1]
            pos = P.position(i0, at)
            fw = norm(P.position(i0, at + .005) - P.position(i0, at - .005))
            side = norm(np.cross(norm(pos), fw))
            vert = np.cross(fw, side)
            V = pos + unit * (verts @ np.array([-side, vert, fw]))  # OBJ is right-handed
            tr = V[faces]
            ns = norm(np.cross(tr[:, 1] - tr[:, 0], tr[:, 2] - tr[:, 0]))
            inten = .62 + .5 * np.abs(ns @ light)
            cols = np.clip(colours * inten[:, None] * 255, 0, 255).astype('uint8').tolist()
            pts = np.round(project(V) * 4).astype('int32')[faces]
            for f in np.argsort(tr.mean(axis=1) @ v.back):
                cv.fillConvexPoly(im, pts[f], cols[f], cv.LINE_AA, 2)

    def overlay(self, im, v, t, project):
        P = self.P
        i, p, arr, stay, stops = v.i, v.p, P.arr, P.stay, P.stops
        ink, paper = (13, 34, 52), (255, 253, 246)
        bold, small, heading = self.bold, self.small, self.heading
        j = i + 1 if t > arr[i + 1] - .4 else i
        if t < arr[j] + stay[j] + .3 and np.max(abs(project(P.points[j] * P.R) - C)) < px(225):
            s = stops[j]
            x, y = project(P.points[j] * P.R)
            # round, not int: a stop centred in a resting view sits at 960 +- 1e-4,
            # and truncating that flips the card by a pixel every frame.
            x, y = round(float(x)), round(float(y))
            name = P.card(j, j - 1 if j > 0 else 0).upper()
            sub = (s.get('labelSubtitle') or s['country']).upper()
            ww = int(max(bold.getlength(name), small.getlength(sub))) + px(126)
            left, top = x - ww // 2, y - px(215)
            if not (px(435) <= left <= px(1485) - ww and px(435) <= top <= px(1370)):
                left, top = px(960) - ww // 2, px(745)
            hh = px(115)
            card = Image.fromarray(im[top:top + hh, left:left + ww])
            draw = ImageDraw.Draw(card)
            draw.rounded_rectangle((0, 0, ww - 1, px(99)), px(18), paper)
            draw.polygon([(ww // 2 - px(14), px(97)), (ww // 2 + px(14), px(97)), (ww // 2, px(114))], paper)
            card.paste(self.flags[j], (px(18), px(28)))
            draw.text((px(99), px(8)), name, font=bold, fill=ink)
            draw.text((px(99), px(53)), sub, font=small, fill=ink)
            im[top:top + hh, left:left + ww] = np.asarray(card)
            if s.get('fireworks'):
                for h in range(10):
                    a = t - arr[j] - h * .41
                    if 0 < a < 1.15:
                        cx = 590 + (h * 157 % 167) if h % 2 == 0 else 1160 + (h * 173 % 190)
                        cy = 600 + h * 103 % 380
                        for q in range(36):
                            theta = q * math.pi / 18 + h
                            r = 163 * (1 - math.exp(-2 * a)) * (.68 + .32 * (q % 2))
                            dx, dy = r * math.cos(theta), r * math.sin(theta)
                            cv.line(im, (round((cx + dx * .85) * S), round((cy + dy * .85 + 60 * a * a) * S)),
                                    (round((cx + dx) * S), round((cy + dy + 60 * a * a) * S)),
                                    [(255, 222, 102), (122, 253, 231), (255, 141, 147)][h % 3],
                                    max(1, int((6 - 5 * a) * S)), cv.LINE_AA)

        title = P.place(i, i) + '  →  ' + P.place(i + 1, i)
        vehicle = P.vehicles[i]['name'].replace('Camper van', 'Van')
        if P.vehicles[i]['id'] == 'motorbike':
            vehicle = 'Hà Giang Loop  /  Motorbike'
        caption, flight = P.captions[i]
        vehicle = caption or vehicle
        if flight:
            vehicle += '   /   ' + flight
        if stops[i].get('fireworks') and t < arr[i] + stay[i]:
            title, vehicle = 'Sydney Harbour', 'New Year’s Eve'
        # The panel and progress bar leave as the outro starts.
        show = 1 - smooth((t - P.end) / .6)
        top_line = f'{i + 1:02d}   /   ' + vehicle.upper()
        counter = ''
        if P.show_km:
            counter = '{:,.0f} km'.format(P.km_before[i] + P.km[i] * p).upper()
        # Long airport names shrink the title to fit the portrait width.
        heading = self.fit(title, 36, (1080 - 100 - 52) * S)
        need_top = small.getlength(top_line) + (small.getlength(counter) + px(60) if counter else 0)
        width = int(px(52) + max(heading.getlength(title), need_top))
        outputs = []
        for size in SIZES:
            w, h = (int(x) for x in size.split('x'))
            out = im[px(420):px(1500)].copy() if w >= h else im[:, px(420):px(1500)].copy()
            if show > 0:
                before = out.copy()
                y0, y1, x0 = px(48), px(171), px(50)
                hud = Image.fromarray(out[y0:y1, x0:x0 + width])
                draw = ImageDraw.Draw(hud)
                draw.rounded_rectangle((0, 0, width - 1, px(122)), px(20), ink)
                draw.text((px(26), px(16)), top_line, font=small, fill=(122, 230, 205))
                if counter:
                    draw.text((width - px(26), px(16)), counter, font=small, fill=paper, anchor='ra')
                draw.text((px(26), px(54)), title, font=heading, fill=paper)
                out[y0:y1, x0:x0 + width] = np.asarray(hud)
                out[-px(7):, :int(out.shape[1] * p)] = (123, 238, 207)
                if show < 1:
                    out = (before * (1 - show) + out * show).astype(np.uint8)
            if v.request:
                self.draw_credit(out)
            if out.shape[:2] != (h, w):  # e.g. 4K portrait is drawn at 2x and downscaled
                out = cv.resize(out, (w, h), interpolation=cv.INTER_AREA)
            outputs.append(out)
        return outputs

    def fit(self, text, size, limit):
        while size > 18:
            font = self.fonts.get(size) or self.fonts.setdefault(size, ImageFont.truetype(FONT, px(size)))
            if font.getlength(text) <= limit:
                return font
            size -= 2
        return self.fonts.get(size) or self.fonts.setdefault(size, ImageFont.truetype(FONT, px(size)))

    def draw_credit(self, out):
        h, w = out.shape[:2]
        pad = px(10)
        lines = [CREDIT]
        if self.credit.getlength(CREDIT) + px(16) > w - 2 * pad:
            lines = ['Imagery: EOxCloudless 2016 by EOX IT Services GmbH,',
                     'contains modified Copernicus Sentinel data 2016, CC BY 4.0']
        width = int(max(self.credit.getlength(x) for x in lines)) + px(16)
        height = px(20) * len(lines) + px(4)
        y0, x0 = h - px(12) - height, w - pad - width
        box = Image.fromarray(out[y0:y0 + height, x0:x0 + width])
        draw = ImageDraw.Draw(box)
        for n, text in enumerate(lines):
            draw.text((px(8), px(3) + px(20) * n), text, font=self.credit, fill=(255, 255, 255), stroke_width=px(2),
                      stroke_fill=(13, 34, 52))
        out[y0:y0 + height, x0:x0 + width] = np.asarray(box)


# ------------------------------------------------------------------- driver
# Output sizes: landscape crops the middle 16:9 band, portrait the middle 9:16 column.
SIZES = ['3840x2160', '1080x1920']
PRESETS = {
    # Final videos (only when asked for: about an hour per project).
    'full': (2, ['3840x2160', '1080x1920']),
    # Quick iteration: one orientation at 480p.
    # Drawn at 960x540 (scale 0.5, whole-pixel grid) and shrunk 11 % to 480p.
    'preview-landscape': (.5, ['854x480']),
    'preview-portrait': (.5, ['480x854']),
}
STATE = {}


def plan_tiles(P, frames, fps, chunks):
    """Every imagery tile the render will read, in the order it is built."""
    keys = set()
    for a, b in chunks:
        current = None
        for n in range(a, b):
            req = camera(P, n / fps).request
            if not req:
                continue
            z, _, box = req
            if current is None or not (current[0] == z and current[1][0] <= box[0] and box[1] <= current[1][1]
                                       and current[1][2] <= box[2] and box[3] <= current[1][3]):
                grown = grow(box)
                current = (z, grown)
                keys.update(tiles.tiles_for(z, *grown))
    return keys


CHUNK_FORMAT = 'travelanim-chunk 2'
ENCODER = ['-c:v', 'libx264', '-preset', 'veryfast', '-crf', '18', '-pix_fmt', 'yuv420p']


def chunk_meta(P, a, b, fps, code):
    """What the frames a..b-1 depend on. Stored next to the chunk (KEY.json) and
    hashed into its name KEY, so any render (of this project, a later version of
    it, or another project sharing the opening legs) can check that a cached
    chunk still fits before reusing it.

    Before the outro a frame only depends on the legs up to the one shown
    (trails), the next stops (cards, titles) and a few style values; 3.5 s of
    margin covers the steadied imagery weight (it looks 3 s ahead). Chunks that reach the outro
    depend on the whole project, so an edit near the end re-renders only the
    chunks from the edited leg on."""
    t1 = b / fps + 3.5
    if t1 < P.end - 1:
        i = journey_state(P, t1)['i']
        style = P.json.get('style') or {}
        scope = 'legs 1-%d, stops 1-%d, style.lineColor/showDistance' % (i + 2, i + 3)
        project = dict(legs=P.json['legs'][:i + 2], stops=P.json['stops'][:i + 3],
                       style={k: style.get(k) for k in ('lineColor', 'showDistance')})
    else:
        scope = 'whole project (reaches the outro)'
        project = P.json
    return dict(format=CHUNK_FORMAT, frames=[a, b], seconds=[round(a / fps, 3), round(b / fps, 3)],
                render=dict(fps=fps, sizes=list(SIZES), scale=S, encoder=ENCODER), code=code,
                depends_on=scope, project=project)


def chunk_key(meta):
    return hashlib.sha256(json.dumps(meta, sort_keys=True, ensure_ascii=False).encode()).hexdigest()[:32]


def prune_chunks(folder, keep_days=7, max_bytes=8 << 30):
    """Drop cached chunks not used for a week, then the least recently used ones above 8 GiB."""
    files = sorted(folder.glob('*.mp4'), key=lambda p: p.stat().st_mtime)
    for part in folder.glob('*.part'):
        if time.time() - part.stat().st_mtime > 86400:
            part.unlink(missing_ok=True)
    total = sum(p.stat().st_size for p in files)
    for p in files:
        if time.time() - p.stat().st_mtime > keep_days * 86400 or total > max_bytes:
            total -= p.stat().st_size
            p.unlink(missing_ok=True)
    for p in folder.glob('*.mp4'):  # chunks without metadata can never be reused
        if not (folder / (p.name.split('-')[0] + '.json')).exists() and time.time() - p.stat().st_mtime > 86400:
            p.unlink(missing_ok=True)
    for meta in folder.glob('*.json'):  # metadata of chunks that are gone
        if not any(folder.glob(meta.stem + '-*.mp4')):
            meta.unlink(missing_ok=True)


def worker(job):
    a, b, fps, folder, key, meta = job
    r = Renderer(STATE['P'], STATE['base'], STATE['distance'], STATE['cache'])
    writers = [subprocess.Popen(['ffmpeg', '-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', size,
                                 '-r', str(fps), '-i', '-', *ENCODER, '-threads', '2',
                                 '-metadata', 'comment=%s %s (see %s.json)' % (CHUNK_FORMAT, key, key), '-f', 'mp4',
                                 os.path.join(folder, '%s-%s.mp4.part' % (key, size))],
                                stdin=subprocess.PIPE) for size in SIZES]
    t0 = time.time()
    for n in range(a, b):
        for out, img in zip(writers, r.frame(n / fps)):
            out.stdin.write(memoryview(np.ascontiguousarray(img)).cast('B'))
        if (n + 1 - a) % 48 == 0:  # heartbeat for watchers
            print('  frame %d (chunk %d-%d), %.1fs per frame' % (n + 1, a, b, (time.time() - t0) / (n + 1 - a)),
                  flush=True)
    for out in writers:
        out.stdin.close()
        assert out.wait() == 0
    for size in SIZES:  # a segment only counts once it is complete
        part = os.path.join(folder, '%s-%s.mp4' % (key, size))
        os.replace(part + '.part', part)
    # Written last: a chunk counts as finished only with matching metadata.
    with open(os.path.join(folder, key + '.json.part'), 'w', encoding='utf8') as out:
        json.dump(meta, out, indent=1, ensure_ascii=False)
    os.replace(os.path.join(folder, key + '.json.part'), os.path.join(folder, key + '.json'))
    return a, b


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('projects', nargs='+')
    ap.add_argument('--fps', type=int, help='frames per second (default: the project\'s export.fps, else 60)')
    ap.add_argument('--jobs', type=int, default=2, help='parallel workers (default 2)')
    ap.add_argument('--out', default='Recordings')
    ap.add_argument('--stills', help='comma-separated times in seconds: write JPEG stills only')
    ap.add_argument('--start', type=float, default=0)
    ap.add_argument('--end', type=float)
    ap.add_argument('--offline', action='store_true', help='fail instead of downloading missing tiles')
    ap.add_argument('--plan', action='store_true',
                    help='only report which chunks can be reused from the cache and which would be rendered')
    ap.add_argument('--resume', action='store_true',
                    help='accepted for compatibility: finished chunks are always reused when they match')
    ap.add_argument('--chunk', type=float, default=10, help='longest chunk in seconds (default 10)')
    ap.add_argument('--preset', choices=sorted(PRESETS), default='full',
                    help='output sizes and render scale (default: full = 3840x2160 and 1080x1920)')
    args = ap.parse_args()
    scale, sizes = PRESETS[args.preset]
    set_scale(scale)
    SIZES[:] = sizes

    base, distance = build_base()
    cache = tiles.TileCache(str(CACHE / 'Tiles' / 's2cloudless'), offline=args.offline)
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    for path in args.projects:
        P = Project(path)
        if args.stills:
            r = Renderer(P, base, distance, cache)
            times = [float(x) for x in args.stills.split(',')]
            keys = set()
            for t in times:
                req = camera(P, t).request
                if req:
                    keys.update(tiles.tiles_for(req[0], *grow(req[2])))
            cache.prefetch(keys)
            for t in times:
                for size, img in zip(SIZES, r.frame(t)):
                    name = out / ('%s-%s-%06.2f.jpg' % (P.name, size, t))
                    cv.imwrite(str(name), img[:, :, ::-1], [cv.IMWRITE_JPEG_QUALITY, 92])
                    print(name, flush=True)
            continue
        fps = args.fps or P.fps
        first = round(args.start * fps)
        last = round((args.end if args.end is not None else P.total) * fps)
        # Chunks sit on a fixed grid from frame 0, so other projects and later
        # renders of the same project line up with them and can reuse them.
        per = max(24, round(args.chunk * fps))
        chunks = [(max(first, a), min(last, a + per)) for a in range(first // per * per, last, per)]
        started = time.time()
        keys = plan_tiles(P, range(first, last), fps, chunks)
        print('%s: %d frames at %d fps, %d imagery tiles needed' % (P.name, last - first, fps, len(keys)), flush=True)
        fetched = cache.prefetch(keys, lambda d, n: print('  downloaded %d / %d' % (d, n), flush=True))
        print('  %d tiles downloaded, %d unavailable' % (fetched - cache.missing, cache.missing), flush=True)
        # Finished chunks live in one shared folder, named by their content key.
        folder = CACHE / 'preview' / 'chunks'
        folder.mkdir(parents=True, exist_ok=True)
        prune_chunks(folder)
        code = {Path(x).name: hashlib.sha256(Path(x).read_bytes()).hexdigest()
                for x in (__file__, tiles.__file__, ROOT / 'Vehicles/vehicles.json', ROOT / 'Data/airports.tsv')}
        metas = {(a, b): chunk_meta(P, a, b, fps, code) for a, b in chunks}
        names = {c: chunk_key(m) for c, m in metas.items()}

        def finished(a, b):
            # The stored metadata must equal what these frames depend on now.
            meta = folder / (names[a, b] + '.json')
            try:
                stored = json.loads(meta.read_text(encoding='utf8'))
            except (OSError, ValueError):
                return False
            return stored == json.loads(json.dumps(metas[a, b])) and all(
                (folder / ('%s-%s.mp4' % (names[a, b], size))).exists() for size in SIZES)

        done = sum(finished(a, b) for a, b in chunks)
        print('  reusing %d of %d chunks from earlier renders' % (done, len(chunks)), flush=True)
        for a, b in chunks:
            if args.plan or not finished(a, b):
                print('    %-6s %7.2f-%7.2fs  %s  depends on %s' % (
                    'reuse' if finished(a, b) else 'render', a / fps, b / fps, names[a, b], metas[a, b]['depends_on']),
                    flush=True)
        if args.plan:
            continue
        STATE.update(P=P, base=base, distance=distance, cache=cache)
        # A worker that dies (e.g. killed for memory) breaks the pool instead of
        # hanging it; the missing chunks are then rendered again, up to 3 times.
        for attempt in range(3):
            todo = [(a, b) for a, b in chunks if not finished(a, b)]
            if not todo:
                break
            if attempt:
                print('  retrying %d chunk(s) after a worker failure' % len(todo), flush=True)
            try:
                with ProcessPoolExecutor(args.jobs, mp_context=get_context('fork')) as pool:
                    jobs = [pool.submit(worker, (a, b, fps, str(folder), names[a, b], metas[a, b])) for a, b in todo]
                    for job in as_completed(jobs):
                        a, b = job.result()
                        done += 1
                        print('  %s chunk %d/%d (frames %d-%d), %.0fs' % (P.name, done, len(chunks), a, b,
                                                                           time.time() - started), flush=True)
            except BrokenProcessPool as e:
                print('  worker failed:', e, flush=True)
        missing = [a for a, b in chunks if not finished(a, b)]
        if missing:
            sys.exit('%s: chunks starting at frames %s failed three times' % (P.name, missing))
        for size in SIZES:
            listing = folder / ('%s-%s.txt' % (P.name, size))
            for a, b in chunks:  # mark as used, for pruning
                os.utime(folder / ('%s-%s.mp4' % (names[a, b], size)))
            listing.write_text(''.join("file '%s-%s.mp4'\n" % (names[a, b], size) for a, b in chunks))
            target = out / ('%s-%s.mp4' % (P.name, size))
            subprocess.run(['ffmpeg', '-v', 'error', '-y', '-f', 'concat', '-safe', '0', '-i', str(listing),
                            '-c', 'copy', '-movflags', '+faststart', str(target)], check=True)
            listing.unlink()
            print('  wrote', target, flush=True)


if __name__ == '__main__':
    main()
