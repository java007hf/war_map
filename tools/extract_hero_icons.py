"""Extract map-specific hero PNGs. Requires: pip install mpyq Pillow dclimplode.
Usage: python tools/extract_hero_icons.py MAP_PATH GAME_DIRECTORY
"""
import io, json, pathlib, re, struct, sys, types, zlib, bz2
import mpyq, dclimplode
from PIL import Image

def archive(path):
    data = path.read_bytes()
    offset = next((i for i in range(0, min(len(data), 1048576), 512) if data[i:i+4] == b'MPQ\x1a'), None)
    if offset is None: raise ValueError('MPQ header not found: ' + str(path))
    return mpyq.MPQArchive(io.BytesIO(data[offset:]), listfile=False)

def block(a, index):
    e = a.block_table[index]
    if not e.flags & 0x80000000 or e.flags & 0x10000: return None
    a.file.seek(e.offset)
    data = a.file.read(e.archived_size)
    def unpack(data, expected):
        if len(data) >= expected: return data
        if e.flags & 0x100: return dclimplode.decompressobj().decompress(data)
        if e.flags & 0x200:
            kind, payload = data[0], data[1:]
            if kind == 2: return zlib.decompress(payload)
            if kind == 8: return dclimplode.decompressobj().decompress(payload)
            if kind == 16: return bz2.decompress(payload)
            raise ValueError('Unsupported MPQ compression: ' + str(kind))
        return data
    if not e.flags & 0x300: return data
    if e.flags & 0x1000000: return unpack(data, e.size)
    sector = 512 << a.header['sector_size_shift']
    count = (e.size + sector - 1) // sector
    offsets = struct.unpack_from('<' + str(count + 1) + 'I', data)
    return b''.join(unpack(data[offsets[i]:offsets[i+1]], min(sector, e.size-i*sector)) for i in range(count))

def read(a, name):
    h = a.get_hash_table_entry(name)
    return block(a, h.block_table_index) if h else None

def main():
    map_path, game = map(pathlib.Path, sys.argv[1:3])
    target = pathlib.Path(__file__).resolve().parents[1] / 'hero-icons'
    target.mkdir(exist_ok=True)
    a = archive(map_path)
    ui = read(a, 'Units\\UnitUI.slk')
    if not ui: raise ValueError('Map unit UI table is required to identify hero IDs')
    hero_ids = set(re.findall(rb'C;X1;Y\d+;K"([A-Z][A-Za-z0-9]{3})"', ui))
    # Optimized maps may remove known filenames; locate their unit text by content.
    sections = {}
    for i, e in enumerate(a.block_table):
        if not 100 < e.size < 5000000: continue
        try: data = block(a, i)
        except Exception: continue
        if not data or b'Art=' not in data: continue
        for code, body in re.findall(r'\[([A-Z][A-Za-z0-9]{3})\]\s*\n(.*?)(?=\n\[|\Z)', data.decode('utf-8-sig', errors='replace').replace('\r',''), re.S):
            if code.encode('ascii') not in hero_ids: continue
            match = re.search(r'^Art=(.+)', body, re.M)
            if match: sections[code] = (match.group(1).strip(), body)
    sources = [a]
    for folder in [game/'YY', game]:
        for name in ['War3Patch.mpq','War3x.mpq','war3.mpq']:
            p = folder/name
            if p.exists(): sources.append(archive(p))
    manifest, missing = {}, []
    for code, (art, body) in sorted(sections.items()):
        for source in sources:
            try:
                data = read(source, art)
                if not data: continue
                Image.open(io.BytesIO(data)).convert('RGBA').save(target/(code+'.png'))
                name = re.search(r'^Name=(.+)', body, re.M)
                manifest[code] = {'icon': art, 'name': name.group(1) if name else code}
                break
            except Exception: continue
        else: missing.append(code)
    (target/'manifest.json').write_text(json.dumps({'map':str(map_path),'heroes':manifest,'missing':missing},ensure_ascii=False,indent=2),encoding='utf-8')
    print('Extracted:',len(manifest),'Missing:',','.join(missing))
if __name__ == '__main__': main()
