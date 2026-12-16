"""Normalize CC0 vehicle OBJ models for TravelAnim.
Output convention (OBJ, right-handed, Y up): forward = +Z, centered on X/Z, bottom at Y=0, Z length = 1.
"""
import os, re, math, shutil, sys
DL = os.environ.get('TA_WORK', '/tmp/travelanim-work') + '/dl'
OUT = sys.argv[1]
K = DL + '/x_kenney_car-kit_3.1/Models/OBJ format/'
T = DL + '/x_kenney_train-kit_0/Models/OBJ format/'
W = DL + '/x_kenney_watercraft_kit_0/Models/OBJ format/'
P = DL + '/x_Public_Transport_0/Public Transport/OBJ/'
TEX = {
  'kenney-car': DL + '/x_kenney_car-kit_3.1/Models/OBJ format/Textures/colormap.png',
  'kenney-train': DL + '/x_kenney_train-kit_0/Models/OBJ format/Textures/colormap.png',
  'kenney-watercraft': DL + '/x_kenney_watercraft_kit_0/Models/OBJ format/Textures/colormap.png',

}
# material overrides by name: (r,g,b) or texture key
BUS = {'Top': (0.86, 0.16, 0.14), 'Material': (0.86, 0.16, 0.14), 'Bottom': (0.18, 0.18, 0.2), 'Bumper': (0.55, 0.56, 0.58),
       'Windows': (0.16, 0.22, 0.3), 'Lights': (1.0, 0.93, 0.6), 'Details': (0.22, 0.22, 0.24)}
SCHOOLBUS = {'Yellow': (0.98, 0.74, 0.08), 'Wheel': (0.12, 0.12, 0.13), 'Windows': (0.16, 0.22, 0.3), 'Bumper': (0.2, 0.2, 0.22),
             'Lights': (1.0, 0.93, 0.6), 'Details': (0.15, 0.15, 0.16)}
BIKE = {'Bike': (0.1, 0.45, 0.85), 'Handle': (0.12, 0.12, 0.13), 'Wheel': (0.12, 0.12, 0.13), 'Material.003': (0.12, 0.12, 0.13)}
JET = {'Material': (0.95, 0.96, 0.97), 'None': (0.82, 0.85, 0.9)}
# id, source, yaw degrees (rotate about +Y, OBJ coords), material override (dict) or texture key
MODELS = [
  ('airliner', DL + '/Jetliner.obj', 0, JET),
  ('helicopter', DL + '/heli2/helicopter.obj', 90, {'default': (0.86, 0.2, 0.16)}),
  ('car-sedan', K + 'sedan.obj', 0, 'kenney-car'),
  ('car-sports', K + 'sedan-sports.obj', 0, 'kenney-car'),
  ('car-suv', K + 'suv.obj', 0, 'kenney-car'),
  ('car-taxi', K + 'taxi.obj', 0, 'kenney-car'),
  ('car-van', K + 'van.obj', 0, 'kenney-car'),
  ('car-police', K + 'police.obj', 0, 'kenney-car'),
  ('truck', K + 'truck.obj', 0, 'kenney-car'),
  ('bus-city', P + 'Bus.obj', 90, BUS),
  ('bus-school', P + 'SchoolBus.obj', 90, SCHOOLBUS),
  ('bicycle', P + 'Bicycle.obj', 0, BIKE),
  ('train-bullet-head', T + 'train-electric-bullet-a.obj', 0, 'kenney-train'),
  ('train-bullet-car', T + 'train-electric-bullet-b.obj', 0, 'kenney-train'),
  ('train-bullet-car2', T + 'train-electric-bullet-c.obj', 0, 'kenney-train'),
  ('train-city-head', T + 'train-electric-city-a.obj', 0, 'kenney-train'),
  ('train-city-car', T + 'train-electric-city-b.obj', 0, 'kenney-train'),
  ('train-city-car2', T + 'train-electric-city-c.obj', 0, 'kenney-train'),
  ('train-double-head', T + 'train-electric-double-a.obj', 0, 'kenney-train'),
  ('train-double-car', T + 'train-electric-double-b.obj', 0, 'kenney-train'),
  ('train-steam-head', T + 'train-locomotive-a.obj', 0, 'kenney-train'),
  ('train-passenger-car', T + 'train-locomotive-passenger-a.obj', 0, 'kenney-train'),
  ('train-diesel-head', T + 'train-diesel-a.obj', 0, 'kenney-train'),
  ('tram', T + 'train-tram-modern.obj', 0, 'kenney-train'),
  ('ship-cruise', W + 'ship-ocean-liner.obj', 0, 'kenney-watercraft'),
  ('ship-ferry', W + 'ship-ocean-liner-small.obj', 0, 'kenney-watercraft'),
  ('ship-cargo', W + 'ship-cargo-a.obj', 0, 'kenney-watercraft'),
  ('boat-sail', W + 'boat-sail-a.obj', 0, 'kenney-watercraft'),
  ('boat-speed', W + 'boat-speed-a.obj', 0, 'kenney-watercraft'),
  ('boat-fishing', W + 'boat-fishing-small.obj', 0, 'kenney-watercraft'),
]
os.makedirs(OUT, exist_ok=True)
for key, src in TEX.items():
    shutil.copy(src, os.path.join(OUT, key + '.png'))

def fmt(x): return ('%.5f' % x).rstrip('0').rstrip('.') if abs(x) > 1e-9 else '0'

for mid, src, yaw, mat in MODELS:
    lines = open(src, encoding='utf-8', errors='ignore').read().splitlines()
    c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
    rot = lambda x, y, z: (x * c + z * s, y, -x * s + z * c)
    V = [rot(*map(float, l.split()[1:4])) for l in lines if l.startswith('v ')]
    xs, ys, zs = zip(*V)
    cx, cz, y0 = (min(xs) + max(xs)) / 2, (min(zs) + max(zs)) / 2, min(ys)
    L = max(zs) - min(zs)
    sc = 1.0 / L
    out = ['# TravelAnim normalized vehicle model: %s (forward +Z, Y up, length 1)' % mid,
           '# Source: %s (CC0)' % os.path.basename(src), 'mtllib %s.mtl' % mid]
    mats = []
    for l in lines:
        if l.startswith('v '):
            x, y, z = rot(*map(float, l.split()[1:4]))
            out.append('v %s %s %s' % (fmt((x - cx) * sc), fmt((y - y0) * sc), fmt((z - cz) * sc)))
        elif l.startswith('vn '):
            x, y, z = rot(*map(float, l.split()[1:4]))
            n = math.sqrt(x * x + y * y + z * z) or 1
            out.append('vn %s %s %s' % (fmt(x / n), fmt(y / n), fmt(z / n)))
        elif l.startswith('vt '):
            p = l.split()
            out.append('vt %s %s' % (p[1], p[2]))
        elif l.startswith('f '):
            out.append('f ' + ' '.join(l.split()[1:]))
        elif l.startswith('usemtl '):
            name = l.split(None, 1)[1].strip()
            if name not in mats: mats.append(name)
            out.append('usemtl ' + name)
        elif l.startswith(('o ', 'g ')):
            out.append(l)
    if not mats:  # ensure at least one material
        mats = ['default']; out.insert(3, 'usemtl default')
    open(os.path.join(OUT, mid + '.obj'), 'w').write('\n'.join(out) + '\n')
    mtl = ['# TravelAnim material library for ' + mid]
    for name in mats:
        mtl.append('newmtl ' + name)
        if isinstance(mat, dict):
            col = mat.get(name, (0.75, 0.75, 0.78))
            mtl.append('Kd %.3f %.3f %.3f' % col)
        else:
            mtl.append('Kd 1 1 1'); mtl.append('map_Kd %s.png' % mat)
    open(os.path.join(OUT, mid + '.mtl'), 'w').write('\n'.join(mtl) + '\n')
    print('%-20s verts=%5d mats=%d size(w,h,l)=(%.2f, %.2f, %.2f)m src' % (mid, len(V), len(mats), (max(xs) - min(xs)), (max(ys) - min(ys)), L))
