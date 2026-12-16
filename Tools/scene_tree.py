import sys, re, os, glob
root = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', 'Assets'))
guid2path = {}
for meta in glob.glob(root + '/**/*.meta', recursive=True):
    try:
        with open(meta, encoding='utf-8', errors='ignore') as f:
            for line in f:
                if line.startswith('guid:'):
                    guid2path[line.split()[1]] = meta[len(root)+1:-5]; break
    except: pass
scene = open(sys.argv[1], encoding='utf-8').read()
docs = re.split(r'^--- !u!(\d+) &(-?\d+).*$', scene, flags=re.M)
objs = {}
for i in range(1, len(docs), 3):
    cls, fid, body = docs[i], docs[i+1], docs[i+2]
    objs[fid] = (cls, body)
gos = {}; comps = {}; parent = {}; tr_of_go = {}
for fid,(cls,body) in objs.items():
    if cls == '1':
        m = re.search(r'm_Name: (.*)', body); gos[fid] = m.group(1) if m else '?'
        act = re.search(r'm_IsActive: (\d)', body); gos[fid] += '' if (act and act.group(1)=='1') else ' [inactive]'
    elif cls in ('4','224'):
        mm = re.search(r'm_GameObject: \{fileID: (-?\d+)\}', body)
        if not mm:
            pi = re.search(r'm_PrefabInstance: \{fileID: (-?\d+)\}', body)
            go = 'prefab'+pi.group(1); 
            pb = objs.get(pi.group(1),('',''))[1]
            nm = re.search(r"propertyPath: m_Name\s+value: (.*)", pb)
            src = re.search(r'm_SourcePrefab: \{fileID: \d+, guid: (\w+)', pb)
            gos[go] = 'PREFAB ' + (nm.group(1) if nm else '?') + ' <' + guid2path.get(src.group(1),'?') + '>'
            tr_of_go[go]=fid; parent[fid]='?'
            if 'm_Father' not in body:
                tp = re.search(r'm_TransformParent: \{fileID: (-?\d+)\}', pb)
                parent[fid] = tp.group(1) if tp else '0'
                continue
        else:
            go = mm.group(1)
        tr_of_go[go] = fid
        p = re.search(r'm_Father: \{fileID: (-?\d+)\}', body).group(1)
        parent[fid] = p
for fid,(cls,body) in objs.items():
    m = re.search(r'm_GameObject: \{fileID: (-?\d+)\}', body)
    if not m: continue
    go = m.group(1)
    if cls == '114':
        s = re.search(r'm_Script: \{fileID: \d+, guid: (\w+)', body)
        name = os.path.basename(guid2path.get(s.group(1), s.group(1))) if s else '?'
    else:
        name = {'4':None,'224':None,'20':'Camera','108':'Light','23':'MeshRenderer','33':'MeshFilter','82':'AudioSource','81':'AudioListener','223':'Canvas','222':'CanvasRenderer','65':'BoxCollider','135':'SphereCollider','64':'MeshCollider','137':'SkinnedMR','198':'Particles','199':'PSRenderer','96':'TrailRenderer','120':'LineRenderer','212':'SpriteRenderer','95':'Animator','54':'Rigidbody','225':'CanvasGroup'}.get(cls, 'cls'+cls)
    if name: comps.setdefault(go, []).append(name)
children = {}
for go, tr in tr_of_go.items():
    children.setdefault(parent[tr], []).append(go)
go_of_tr = {v:k for k,v in tr_of_go.items()}
maxdepth = int(sys.argv[2]) if len(sys.argv)>2 else 99
def pr(go, d):
    if d > maxdepth: return
    print('  '*d + gos.get(go,'?') + '  {' + ', '.join(comps.get(go, [])) + '}  #' + go)
    for c in children.get(tr_of_go[go], []): pr(c, d+1)
for go in children.get('0', []): pr(go, 0)
