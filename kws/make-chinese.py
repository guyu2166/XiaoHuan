# Build-time only. Read a downloaded PyPI wheel without importing or installing it.
from pathlib import Path
import re, zipfile, json
here = Path(__file__).resolve().parent
src = zipfile.ZipFile(next((here/'work').glob('pypinyin-0.55.0*.whl')))
assets = here/'assets'
table = json.loads(src.read('pypinyin/pinyin_dict.json'))
tokens = {s.split()[0] for s in (assets/'model/tokens.txt').read_text('utf-8').splitlines()}
lines = []
for code, values in table.items():
    if int(code)>65535:
        continue
    c=chr(int(code))
    for syllable in values.split(','):
        if c=='嘿': syllable='hēi'
        pieces = re.sub('^(zh|ch|sh|[bpmfdtnlgkhjqxrzcsyw])', r'\1 ', syllable).split()
        if all(t in tokens for t in pieces):
            lines.append(c+' '+' '.join(pieces)+'\n')
            break
(assets/'model/zh.txt').write_text(''.join(lines),encoding='utf-8')
(assets/'licenses/pypinyin-LICENSE.txt').write_bytes(src.read('pypinyin-0.55.0.dist-info/licenses/LICENSE.txt'))
print(len(lines),'Chinese pronunciations')
