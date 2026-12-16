import json, csv, os, sys
SRC = os.environ.get('TA_WORK', '/tmp/travelanim-work') + '/dbsrc'
OUT = sys.argv[1]; os.makedirs(OUT, exist_ok=True)
G = SRC + '/gnc/geonamescache/data/'
clean = lambda s: (s or '').replace('\t', ' ').replace('\n', ' ').strip()
# Countries
countries = json.load(open(G + 'countries.json'))
names_override = {'US': 'United States', 'GB': 'United Kingdom', 'KR': 'South Korea', 'KP': 'North Korea', 'RU': 'Russia',
                  'CZ': 'Czechia', 'VN': 'Vietnam', 'LA': 'Laos', 'SY': 'Syria', 'IR': 'Iran', 'BO': 'Bolivia', 'VE': 'Venezuela',
                  'TZ': 'Tanzania', 'MD': 'Moldova', 'MK': 'North Macedonia', 'CD': 'DR Congo', 'CG': 'Republic of the Congo',
                  'FM': 'Micronesia', 'PS': 'Palestine', 'TW': 'Taiwan', 'BN': 'Brunei', 'CI': "Côte d'Ivoire", 'VA': 'Vatican City'}
rows = []
for c in countries.values():
    iso = c['iso']; rows.append((iso, c['iso3'], names_override.get(iso, c['name']), c['continentcode'], clean(c.get('capital'))))
# a few codes used by OurAirports / flags but missing in geonames
have = {r[0] for r in rows}
for line in csv.DictReader(open(SRC + '/countries.csv', encoding='utf-8')):
    if line['code'] not in have:
        rows.append((line['code'], '', line['name'], line['continent'], ''))
rows.sort(key=lambda r: r[2])
with open(OUT + '/countries.tsv', 'w', encoding='utf-8') as f:
    f.write('# iso2\tiso3\tname\tcontinent\tcapital\n')
    for r in rows: f.write('\t'.join(r) + '\n')
print('countries', len(rows))
# Cities (GeoNames cities1000, CC BY 4.0)
us_states = {s['code']: s['name'] for s in json.load(open(G + 'us_states.json')).values()}
cities = json.load(open(G + 'cities1000.json'))
crow = []
for c in cities.values():
    adm = c.get('admin1code', '') or ''
    if c['countrycode'] == 'US': adm = us_states.get(adm, adm)
    crow.append((clean(c['name']), c['countrycode'], clean(adm), '%.4f' % c['latitude'], '%.4f' % c['longitude'], str(int(c['population']))))
crow.sort(key=lambda r: -int(r[5]))
with open(OUT + '/cities.tsv', 'w', encoding='utf-8') as f:
    f.write('# name\tcountry\tadmin1\tlat\tlon\tpopulation   (GeoNames cities1000, CC BY 4.0, sorted by population)\n')
    for r in crow: f.write('\t'.join(r) + '\n')
print('cities', len(crow))
# Airports (OurAirports, public domain)
arow = []
for a in csv.DictReader(open(SRC + '/airports.csv', encoding='utf-8')):
    t = a['type']; iata = a['iata_code'].strip()
    if not iata or len(iata) != 3: continue
    if t == 'large_airport': size = 'L'
    elif t == 'medium_airport': size = 'M'
    elif t == 'small_airport' and a['scheduled_service'] == 'yes': size = 'S'
    else: continue
    icao = a['icao_code'].strip() or (a['ident'] if len(a['ident']) == 4 and a['ident'].isalpha() else '')
    arow.append((iata, icao, clean(a['name']), clean(a['municipality']), a['iso_country'], '%.4f' % float(a['latitude_deg']), '%.4f' % float(a['longitude_deg']), size))
order = {'L': 0, 'M': 1, 'S': 2}
arow.sort(key=lambda r: (order[r[7]], r[0]))
with open(OUT + '/airports.tsv', 'w', encoding='utf-8') as f:
    f.write('# iata\ticao\tname\tcity\tcountry\tlat\tlon\tsize(L/M/S)   (OurAirports, public domain)\n')
    for r in arow: f.write('\t'.join(r) + '\n')
print('airports', len(arow), {k: sum(1 for r in arow if r[7] == k) for k in 'LMS'})
