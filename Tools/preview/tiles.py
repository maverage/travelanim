"""Cached Sentinel-2 cloudless 2016 imagery (EOxCloudless, CC BY 4.0).

The `s2cloudless` WMTS layer uses the WGS84 tile matrix set: level z has
2**(z+1) x 2**z tiles of 256 px, starting at 90N / 180W, so a tile spans
180 / 2**z degrees. That grid matches the globe's equirectangular maps.

Tiles are downloaded once and kept in the cache folder, so later renders run
offline. Downloads are sequential-ish (a few threads), identify the client and
back off on errors, to keep the traffic reasonable as EOX asks.
"""
import os
import time
import threading
import urllib.request
import urllib.error
from concurrent.futures import ThreadPoolExecutor
from collections import OrderedDict

import cv2 as cv
import numpy as np

URL = 'https://tiles.maps.eox.at/wmts/1.0.0/s2cloudless/default/WGS84/{z}/{row}/{col}.jpg'
CREDIT = 'EOxCloudless 2016 by EOX IT Services GmbH (contains modified Copernicus Sentinel data 2016), CC BY 4.0'
TILE = 256
MAX_LEVEL = 13  # about 10 m per pixel at the equator


def tile_degrees(z):
    return 180.0 / (1 << z)


class TileCache:
    def __init__(self, folder, offline=False, threads=4):
        self.folder = folder
        self.offline = offline
        self.threads = threads
        self.memory = OrderedDict()
        self.lock = threading.Lock()
        self.downloaded = 0
        self.missing = 0

    def path(self, z, row, col):
        return os.path.join(self.folder, str(z), str(row), '%d.jpg' % col)

    def _download(self, key):
        z, row, col = key
        target = self.path(*key)
        if os.path.exists(target):
            return True
        if self.offline:
            return False
        url = URL.format(z=z, row=row, col=col)
        request = urllib.request.Request(url, headers={'User-Agent': 'TravelAnim-preview/1 (tile cache)'})
        for attempt in range(5):
            try:
                with urllib.request.urlopen(request, timeout=30) as response:
                    data = response.read()
                os.makedirs(os.path.dirname(target), exist_ok=True)
                temporary = target + '.part%d' % threading.get_ident()
                with open(temporary, 'wb') as f:
                    f.write(data)
                os.replace(temporary, target)
                with self.lock:
                    self.downloaded += 1
                return True
            except urllib.error.HTTPError as error:
                if error.code == 404:
                    return False
                time.sleep(2 ** attempt)
            except (urllib.error.URLError, TimeoutError, ConnectionError):
                time.sleep(2 ** attempt)
        return False

    def prefetch(self, keys, report=None):
        keys = sorted(k for k in set(keys) if not os.path.exists(self.path(*k)))
        if not keys:
            return 0
        if self.offline:
            raise SystemExit('%d imagery tiles are not cached and --offline was given' % len(keys))
        done = 0
        with ThreadPoolExecutor(self.threads) as pool:
            for ok in pool.map(self._download, keys):
                done += 1
                if not ok:
                    self.missing += 1
                if report and done % 500 == 0:
                    report(done, len(keys))
        return len(keys)

    def tile(self, z, row, col):
        key = (z, row, col)
        with self.lock:
            if key in self.memory:
                self.memory.move_to_end(key)
                return self.memory[key]
        image = None
        if os.path.exists(self.path(*key)) or self._download(key):
            image = cv.imread(self.path(*key), cv.IMREAD_COLOR)
        if image is None:
            image = np.zeros((TILE, TILE, 3), np.uint8)
            image[:] = (0, 0, 0)
            ok = False
        else:
            image = image[:, :, ::-1]
            ok = True
        with self.lock:
            self.memory[key] = (image, ok)
            while len(self.memory) > 1500:
                self.memory.popitem(last=False)
        return image, ok


def tiles_for(z, lat0, lat1, lon0, lon1):
    """Tile keys covering a lat/lon box (lon may run past 180; it wraps)."""
    d = tile_degrees(z)
    rows = range(max(0, int((90 - lat1) // d)), min((1 << z) - 1, int((90 - lat0) // d)) + 1)
    cols = range(int((lon0 + 180) // d), int((lon1 + 180) // d) + 1)
    n = 1 << (z + 1)
    return [(z, r, c % n) for r in rows for c in cols]


class Mosaic:
    """Tiles of one level pasted into one image with a lat/lon transform."""

    def __init__(self, cache, z, lat0, lat1, lon0, lon1):
        d = tile_degrees(z)
        self.z = z
        self.row0 = max(0, int((90 - lat1) // d))
        row1 = min((1 << z) - 1, int((90 - lat0) // d))
        self.col0 = int((lon0 + 180) // d)
        col1 = int((lon1 + 180) // d)
        n = 1 << (z + 1)
        self.image = np.zeros(((row1 - self.row0 + 1) * TILE, (col1 - self.col0 + 1) * TILE, 3), np.uint8)
        self.valid = np.zeros(((row1 - self.row0 + 1) * TILE, (col1 - self.col0 + 1) * TILE), np.uint8)
        for r in range(self.row0, row1 + 1):
            for c in range(self.col0, col1 + 1):
                tile, ok = cache.tile(z, r, c % n)
                y, x = (r - self.row0) * TILE, (c - self.col0) * TILE
                self.image[y:y + TILE, x:x + TILE] = tile
                self.valid[y:y + TILE, x:x + TILE] = 255 if ok else 0
        self.pixel_degrees = d / TILE
        self.lat_top = 90 - self.row0 * d
        self.lon_left = self.col0 * d - 180
        self.bounds = (90 - (row1 + 1) * d, self.lat_top, self.lon_left, (col1 + 1) * d - 180)

    def contains(self, z, lat0, lat1, lon0, lon1):
        b = self.bounds
        return z == self.z and b[0] <= lat0 and lat1 <= b[1] and b[2] <= lon0 and lon1 <= b[3]

    def pixel(self, lat, lon):
        """Mosaic pixel coordinates (cv.remap convention) for lat/lon in degrees."""
        lon = (lon - self.lon_left) % 360.0
        x = lon / self.pixel_degrees - 0.5
        y = (self.lat_top - lat) / self.pixel_degrees - 0.5
        return x, y
