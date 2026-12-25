"""Disegni vettoriali del logo B "Occhio che veglia" (dalla tavola V2-InteXSentinel-B approvata il 2026-12-12)."""
FULL_DEFS = '''<linearGradient id="g" x1="4" y1="4" x2="60" y2="60" gradientUnits="userSpaceOnUse"><stop offset="0" stop-color="#b28cff"/><stop offset="0.55" stop-color="#ffffff" stop-opacity="0.9"/><stop offset="1" stop-color="#ffc857"/></linearGradient>
<linearGradient id="h" x1="4" y1="4" x2="60" y2="60" gradientUnits="userSpaceOnUse"><stop offset="0" stop-color="#b28cff"/><stop offset="1" stop-color="#ffc857"/></linearGradient>
<radialGradient id="c" cx="0.38" cy="0.35" r="0.7"><stop offset="0" stop-color="#ffffff"/><stop offset="0.45" stop-color="#e9f2ff"/><stop offset="1" stop-color="#b28cff"/></radialGradient>
<linearGradient id="s" x1="32" y1="32" x2="40" y2="18" gradientUnits="userSpaceOnUse"><stop offset="0" stop-color="#ffc857" stop-opacity="0"/><stop offset="1" stop-color="#ffc857" stop-opacity="0.55"/></linearGradient>
<filter id="f" x="-30%" y="-30%" width="160%" height="160%"><feGaussianBlur stdDeviation="1.1" result="b"/><feMerge><feMergeNode in="b"/><feMergeNode in="SourceGraphic"/></feMerge></filter>'''
FULL_BODY = '''<path d="M2.5 32 Q32 4 61.5 32 Q32 60 2.5 32 Z" fill="#0c1226" fill-opacity="0.7" stroke="url(#h)" stroke-width="1.6" stroke-linejoin="round"/>
<path d="M8 32 Q32 11.5 56 32 Q32 52.5 8 32 Z" fill="none" stroke="#b28cff" stroke-opacity="0.35" stroke-width="0.5"/>
<circle cx="32" cy="32" r="15.6" fill="none" stroke="url(#g)" stroke-width="1.5"/>
<path d="MINORTICKS" stroke="#b28cff" stroke-opacity="0.55" stroke-width="0.4"/>
<path d="M43.80 32.00 L46.40 32.00 M42.22 37.90 L44.47 39.20 M37.90 42.22 L39.20 44.47 M32.00 43.80 L32.00 46.40 M26.10 42.22 L24.80 44.47 M21.78 37.90 L19.53 39.20 M20.20 32.00 L17.60 32.00 M21.78 26.10 L19.53 24.80 M26.10 21.78 L24.80 19.53 M32.00 20.20 L32.00 17.60 M37.90 21.78 L39.20 19.53 M42.22 26.10 L44.47 24.80" stroke="#ffc857" stroke-opacity="0.9" stroke-width="0.8"/>
<path d="M32 32 L29.64 18.61 A13.6 13.6 0 0 1 43.14 24.20 Z" fill="url(#s)"/>
<path d="M32 32 L43.14 24.20" stroke="#ffc857" stroke-width="1" filter="url(#f)"/>
<path d="M10 12 L15 17 M54 12 L49 17 M10 52 L15 47 M54 52 L49 47" stroke="#ffc857" stroke-width="2.2" stroke-linecap="round" filter="url(#f)"/>
<circle cx="8.6" cy="10.6" r="1" fill="#ffffff" opacity="0.7"/><circle cx="55.4" cy="10.6" r="1" fill="#ffffff" opacity="0.7"/><circle cx="8.6" cy="53.4" r="1" fill="#ffffff" opacity="0.7"/><circle cx="55.4" cy="53.4" r="1" fill="#ffffff" opacity="0.7"/>
<circle cx="32" cy="32" r="9.2" fill="#b28cff" opacity="0.14"/><circle cx="32" cy="32" r="7.4" fill="none" stroke="#ffffff" stroke-opacity="0.35" stroke-width="0.6"/><circle cx="32" cy="32" r="4.4" fill="url(#c)" filter="url(#f)"/><ellipse cx="30.59" cy="30.33" rx="1.67" ry="1.06" fill="#ffffff" opacity="0.9"/>'''
# use original minor ticks verbatim
MINOR="M44.49 33.64 L46.28 33.88 M44.17 35.26 L45.91 35.73 M43.64 36.82 L45.30 37.51 M42.00 39.67 L43.42 40.77 M40.91 40.91 L42.18 42.18 M39.67 42.00 L40.77 43.42 M36.82 43.64 L37.51 45.30 M35.26 44.17 L35.73 45.91 M33.64 44.49 L33.88 46.28 M30.36 44.49 L30.12 46.28 M28.74 44.17 L28.27 45.91 M27.18 43.64 L26.49 45.30 M24.33 42.00 L23.23 43.42 M23.09 40.91 L21.82 42.18 M22.00 39.67 L20.58 40.77 M20.36 36.82 L18.70 37.51 M19.83 35.26 L18.09 35.73 M19.51 33.64 L17.72 33.88 M19.51 30.36 L17.72 30.12 M19.83 28.74 L18.09 28.27 M20.36 27.18 L18.70 26.49 M22.00 24.33 L20.58 23.23 M23.09 23.09 L21.82 21.82 M24.33 22.00 L23.23 20.58 M27.18 20.36 L26.49 18.70 M28.74 19.83 L28.27 18.09 M30.36 19.51 L30.12 17.72 M33.64 19.51 L33.88 17.72 M35.26 19.83 L35.73 18.09 M36.82 20.36 L37.51 18.70 M39.67 22.00 L40.77 20.58 M40.91 23.09 L42.18 21.82 M42.00 24.33 L43.42 23.23 M43.64 27.18 L45.30 26.49 M44.17 28.74 L45.91 28.27 M44.49 30.36 L46.28 30.12"
FULL_BODY=FULL_BODY.replace("MINORTICKS",MINOR)
SIMPLE='''<defs><linearGradient id="g" x1="0" y1="0" x2="64" y2="64" gradientUnits="userSpaceOnUse"><stop offset="0" stop-color="#b28cff"/><stop offset="1" stop-color="#ffc857"/></linearGradient></defs>
<path d="M3 32 Q32 6 61 32 Q32 58 3 32 Z" fill="none" stroke="url(#g)" stroke-width="5" stroke-linejoin="round"/>
<circle cx="32" cy="32" r="12" fill="none" stroke="#ffc857" stroke-width="4.5"/>
<circle cx="32" cy="32" r="5.5" fill="#ffffff"/>
<path d="M8 9 L15 16 M56 9 L49 16 M8 55 L15 48 M56 55 L49 48" stroke="#ffc857" stroke-width="4.5" stroke-linecap="round"/>'''
def full(): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><defs>{FULL_DEFS}</defs>{FULL_BODY}</svg>'
def simple(): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">{SIMPLE}</svg>'
def tile(): return ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 104 104"><defs><linearGradient id="t" x1="0" y1="0" x2="0.35" y2="1"><stop offset="0" stop-color="#141c33"/><stop offset="1" stop-color="#080c18"/></linearGradient>'
  + FULL_DEFS + '</defs><rect x="0.5" y="0.5" width="103" height="103" rx="24" fill="url(#t)" stroke="#a0beff" stroke-opacity="0.18"/>'
  + '<g transform="translate(14 14) scale(1.1875)">' + FULL_BODY + '</g></svg>')
