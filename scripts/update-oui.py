"""Rigenera src/IntExt.Core/Lan/oui.txt.gz (produttori delle schede di rete, registro IEEE MA-L).

Uso: python -I scripts/update-oui.py <index.json del pacchetto npm oui-data> 
Il pacchetto oui-data (BSD-2-Clause, https://github.com/silverwind/oui-data) è una copia del registro pubblico IEEE.
Il file prodotto contiene una riga "AABBCC<TAB>Nome" per prefisso, ordinata; l'app lo legge offline.
"""
import gzip
import json
import sys

data = json.load(open(sys.argv[1], encoding="utf-8"))
lines = []
for prefix, text in sorted(data.items()):
    if len(prefix) != 6:
        continue
    name = " ".join(text.split("\n")[0].split()).strip()
    if name:
        lines.append(f"{prefix.upper()}\t{name}")
out = "src/IntExt.Core/Lan/oui.txt.gz"
with gzip.GzipFile(out, "wb", compresslevel=9, mtime=0) as f:
    f.write(("\n".join(lines) + "\n").encode("utf-8"))
print(len(lines), "prefissi scritti in", out)
