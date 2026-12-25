"""Rigenera l'icona e il logo di InteX Sentinel (logo B "Occhio che veglia") da marks.py.

Uso (serve Node con Playwright e Chromium):  python3 scripts/branding/make_icons.py
Scrive src/IntExt.App/Assets/app.ico (16/20/24 px = glifo semplificato, 32-64 px = logo completo,
256 px = logo su riquadro scuro), logo.png (512 px, sfondo trasparente) e logo.svg.
"""
import json, os, struct, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import marks  # noqa: E402

ASSETS = os.path.join(HERE, "..", "..", "src", "IntExt.App", "Assets")
ICO_SIZES = [16, 20, 24, 32, 40, 48, 64, 256]

with tempfile.TemporaryDirectory() as tmp:
    jobs = []
    for s in ICO_SIZES:
        svg = marks.simple() if s <= 24 else marks.tile() if s == 256 else marks.full()
        jobs.append(dict(size=s, svg=svg, out=os.path.join(tmp, f"ico-{s}.png")))
    jobs.append(dict(size=512, svg=marks.full(), out=os.path.join(ASSETS, "logo.png")))
    jobs_file = os.path.join(tmp, "jobs.json")
    with open(jobs_file, "w") as f:
        json.dump(jobs, f)
    subprocess.run(["node", os.path.join(HERE, "render.js"), jobs_file], check=True)

    data = [open(os.path.join(tmp, f"ico-{s}.png"), "rb").read() for s in ICO_SIZES]
    offset = 6 + 16 * len(ICO_SIZES)
    entries = b""
    for s, d in zip(ICO_SIZES, data):
        entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(d), offset)
        offset += len(d)
    with open(os.path.join(ASSETS, "app.ico"), "wb") as f:
        f.write(struct.pack("<HHH", 0, 1, len(ICO_SIZES)) + entries + b"".join(data))

with open(os.path.join(ASSETS, "logo.svg"), "w") as f:
    f.write(marks.full())
print("Icona e logo rigenerati in", os.path.normpath(ASSETS))
