#!/usr/bin/env python3
"""Genera los mockups de referencia de Evals~/cases/<id>/mockup.png.

Son imagenes propias del proyecto (licencia del repo): no hay material de terceros.
Reproducible: sin azar, sin reloj y con la fuente que trae Pillow, asi que volver a
ejecutarlo produce los mismos bytes en cualquier maquina con la misma version de Pillow.

Uso (desde la raiz del repo):
    uv run --with pillow python Evals~/cases/generate_mockups.py

Los casos son fijos: para cambiar uno, crea un caso nuevo (ver la regla `evals`).
"""

from __future__ import annotations

from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent

# Paleta fija (RGB). No cambiar: cambiaria la referencia de todos los casos.
C = {
    "bg": (18, 22, 34),
    "panel": (32, 38, 58),
    "line": (60, 70, 96),
    "fg": (235, 238, 245),
    "muted": (150, 160, 185),
    "accent": (74, 132, 235),
    "good": (70, 190, 120),
    "warn": (235, 170, 60),
    "bad": (220, 80, 80),
    "light": (242, 244, 248),
    "ink": (30, 34, 44),
    "card": (255, 255, 255),
    "sky": (120, 190, 240),
    "earth": (120, 150, 90),
    "stone": (150, 130, 120),
}

# (id, ancho, alto, pantalla)
CASES = [
    ("case-01-login-movil", 1080, 1920, "login"),
    ("case-02-ajustes-escritorio", 1920, 1080, "settings"),
    ("case-03-inventario-tableta", 1536, 2048, "inventory"),
    ("case-04-hud-escritorio", 1920, 1080, "hud"),
    ("case-05-tienda-movil", 1080, 1920, "shop"),
    ("case-06-menu-principal-escritorio", 1920, 1080, "main_menu"),
    ("case-07-dialogo-tableta-apaisada", 2048, 1536, "dialog"),
    ("case-08-mensajes-movil-compacto", 750, 1334, "messages"),
    ("case-09-perfil-movil-alto", 1170, 2532, "profile"),
    ("case-10-pausa-hd", 1280, 720, "pause"),
]


def font(size: float) -> ImageFont.FreeTypeFont | ImageFont.ImageFont:
    # Fuente incluida en Pillow (>= 10.1): reproducible entre maquinas.
    return ImageFont.load_default(size=max(8, int(size)))


def ctext(d: ImageDraw.ImageDraw, cx: float, cy: float, s: str, f, fill) -> None:
    l, t, r, b = d.textbbox((0, 0), s, font=f)
    d.text((cx - (r - l) / 2 - l, cy - (b - t) / 2 - t), s, font=f, fill=fill)


def rr(d, box, radius, fill, outline=None) -> None:
    d.rounded_rectangle(box, radius=radius, fill=fill, outline=outline, width=2 if outline else 0)


def button(d, box, label, f, color, fg, radius) -> None:
    rr(d, box, radius, color)
    x0, y0, x1, y1 = box
    ctext(d, (x0 + x1) / 2, (y0 + y1) / 2, label, f, fg)


def vgrad(d, W, H, top, bottom) -> None:
    for y in range(H):
        t = y / max(1, H - 1)
        col = tuple(int(top[i] + (bottom[i] - top[i]) * t) for i in range(3))
        d.line([(0, y), (W, y)], fill=col)


def header(d, W, k, title, bg, fg) -> int:
    h = int(150 * k)
    d.rectangle([0, 0, W, h], fill=bg)
    d.text((int(60 * k), int(h / 2 - 28 * k)), title, font=font(56 * k), fill=fg)
    return h


def tab_bar(d, W, H, k, labels, active, bg, fg, accent) -> None:
    h = int(150 * k)
    d.rectangle([0, H - h, W, H], fill=bg)
    n = len(labels)
    for i, lab in enumerate(labels):
        cx = W * (i + 0.5) / n
        col = accent if i == active else fg
        ctext(d, cx, H - h / 2, lab, font(34 * k), col)


# ---------------------------------------------------------------- pantallas

def login(d, W, H, k):
    vgrad(d, W, H, C["bg"], (10, 12, 20))
    cx = W // 2
    r = int(90 * k)
    cy = int(H * 0.18)
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=C["accent"])
    ctext(d, cx, cy, "UA", font(70 * k), C["fg"])
    ctext(d, cx, int(H * 0.33), "Iniciar sesion", font(64 * k), C["fg"])
    fw = int(W * 0.78)
    fx = (W - fw) // 2
    fh = int(120 * k)
    for i, label in enumerate(["Usuario", "Contrasena"]):
        y = int(H * 0.42) + i * int(190 * k)
        d.text((fx, y - int(52 * k)), label, font=font(34 * k), fill=C["muted"])
        rr(d, [fx, y, fx + fw, y + fh], int(18 * k), C["panel"], C["line"])
        value = "jugador_01" if i == 0 else "********"
        d.text((fx + int(30 * k), y + int(38 * k)), value, font=font(40 * k), fill=C["fg"])
    by = int(H * 0.42) + int(420 * k)
    button(d, [fx, by, fx + fw, by + int(130 * k)], "Entrar", font(44 * k), C["accent"], C["fg"], int(24 * k))
    ctext(d, cx, by + int(230 * k), "Olvidaste tu contrasena?", font(34 * k), C["muted"])


def settings(d, W, H, k):
    d.rectangle([0, 0, W, H], fill=C["bg"])
    h = header(d, W, k, "Ajustes", C["panel"], C["fg"])
    side = int(W * 0.24)
    d.rectangle([0, h, side, H], fill=(24, 29, 46))
    for i, lab in enumerate(["Graficos", "Audio", "Controles", "Idioma", "Accesibilidad"]):
        y = h + int(40 * k) + i * int(110 * k)
        col = C["accent"] if i == 1 else C["fg"]
        if i == 1:
            rr(d, [int(20 * k), y - int(20 * k), side - int(20 * k), y + int(70 * k)], int(16 * k), C["panel"])
        d.text((int(50 * k), y), lab, font=font(40 * k), fill=col)
    x0 = side + int(80 * k)
    rows = [("Volumen general", 0.8), ("Musica", 0.55), ("Efectos", 0.7), ("Voces", 0.4)]
    for i, (lab, v) in enumerate(rows):
        y = h + int(90 * k) + i * int(170 * k)
        d.text((x0, y), lab, font=font(40 * k), fill=C["fg"])
        tx0, tx1 = x0, W - int(120 * k)
        ty = y + int(90 * k)
        d.rounded_rectangle([tx0, ty, tx1, ty + int(14 * k)], radius=int(7 * k), fill=C["line"])
        kx = tx0 + (tx1 - tx0) * v
        r = int(24 * k)
        d.ellipse([kx - r, ty + int(7 * k) - r, kx + r, ty + int(7 * k) + r], fill=C["accent"])
    ty = h + int(90 * k) + 4 * int(170 * k)
    for i, (lab, on) in enumerate([("Vibracion", True), ("Subtitulos", False), ("Pantalla completa", True)]):
        y = ty + i * int(120 * k)
        d.text((x0, y), lab, font=font(40 * k), fill=C["fg"])
        bx = W - int(260 * k)
        rr(d, [bx, y, bx + int(120 * k), y + int(60 * k)], int(30 * k), C["good"] if on else C["line"])
        kx = bx + int(90 * k) if on else bx + int(30 * k)
        d.ellipse([kx - int(24 * k), y + int(6 * k), kx + int(24 * k), y + int(54 * k)], fill=C["fg"])
    button(d, [W - int(360 * k), H - int(120 * k), W - int(60 * k), H - int(40 * k)], "Aplicar",
           font(40 * k), C["accent"], C["fg"], int(20 * k))


def inventory(d, W, H, k):
    d.rectangle([0, 0, W, H], fill=C["light"])
    h = header(d, W, k, "Inventario", C["ink"], C["card"])
    d.text((int(60 * k), h + int(40 * k)), "Materiales - 24/40", font=font(38 * k), fill=C["ink"])
    cols, pad, gap = 4, int(60 * k), int(30 * k)
    cell = (W - 2 * pad - (cols - 1) * gap) // cols
    palette = [C["sky"], C["earth"], C["stone"], C["warn"], C["good"], C["bad"], C["accent"]]
    y0 = h + int(120 * k)
    for i in range(20):
        r_, c_ = divmod(i, cols)
        x = pad + c_ * (cell + gap)
        y = y0 + r_ * (cell + gap)
        if y + cell > H - int(200 * k):
            break
        rr(d, [x, y, x + cell, y + cell], int(24 * k), C["card"], (210, 214, 224))
        shape = i % 3
        m = int(cell * 0.22)
        col = palette[i % len(palette)]
        if shape == 0:
            d.ellipse([x + m, y + m, x + cell - m, y + cell - m], fill=col)
        elif shape == 1:
            d.rounded_rectangle([x + m, y + m, x + cell - m, y + cell - m], radius=int(14 * k), fill=col)
        else:
            d.polygon([(x + cell / 2, y + m), (x + cell - m, y + cell - m), (x + m, y + cell - m)], fill=col)
        if i % 4 != 3:
            rr(d, [x + cell - int(70 * k), y + cell - int(56 * k), x + cell - int(14 * k), y + cell - int(14 * k)],
               int(10 * k), C["ink"])
            ctext(d, x + cell - int(42 * k), y + cell - int(35 * k), str(1 + i * 3 % 9), font(30 * k), C["card"])
    tab_bar(d, W, H, k, ["Todo", "Armas", "Pociones", "Materiales"], 0, C["ink"], C["card"], C["sky"])


def hud(d, W, H, k):
    vgrad(d, W, H, (60, 110, 160), (30, 60, 40))
    # Barra de vida arriba a la izquierda
    d.text((int(40 * k), int(40 * k)), "Nivel 12", font=font(36 * k), fill=C["fg"])
    rr(d, [int(40 * k), int(100 * k), int(520 * k), int(140 * k)], int(12 * k), (40, 40, 40))
    rr(d, [int(40 * k), int(100 * k), int(40 * k) + int(480 * k * 0.72), int(140 * k)], int(12 * k), C["good"])
    rr(d, [int(40 * k), int(160 * k), int(520 * k), int(185 * k)], int(10 * k), (40, 40, 40))
    rr(d, [int(40 * k), int(160 * k), int(40 * k) + int(480 * k * 0.4), int(185 * k)], int(10 * k), C["accent"])
    # Puntuacion arriba al centro
    ctext(d, W // 2, int(70 * k), "2 480", font(60 * k), C["fg"])
    # Minimapa arriba a la derecha
    ms = int(260 * k)
    mx, my = W - ms - int(40 * k), int(40 * k)
    rr(d, [mx, my, mx + ms, my + ms], int(20 * k), (20, 30, 25), C["line"])
    d.ellipse([mx + ms / 2 - 8 * k, my + ms / 2 - 8 * k, mx + ms / 2 + 8 * k, my + ms / 2 + 8 * k], fill=C["warn"])
    d.ellipse([mx + ms * 0.7, my + ms * 0.3, mx + ms * 0.7 + 14 * k, my + ms * 0.3 + 14 * k], fill=C["bad"])
    # Botones de habilidad abajo al centro
    labels = ["1", "2", "3", "4", "R"]
    r = int(56 * k)
    gap = int(40 * k)
    total = len(labels) * (2 * r) + (len(labels) - 1) * gap
    x = (W - total) // 2 + r
    cy = H - int(120 * k)
    for lab in labels:
        d.ellipse([x - r, cy - r, x + r, cy + r], fill=C["panel"], outline=C["accent"], width=max(2, int(4 * k)))
        ctext(d, x, cy, lab, font(40 * k), C["fg"])
        x += 2 * r + gap
    # Objetivo abajo a la izquierda
    rr(d, [int(40 * k), H - int(260 * k), int(560 * k), H - int(180 * k)], int(16 * k), (0, 0, 0))
    d.text((int(70 * k), H - int(240 * k)), "Objetivo: llega al puente", font=font(38 * k), fill=C["fg"])


def shop(d, W, H, k):
    d.rectangle([0, 0, W, H], fill=C["light"])
    h = header(d, W, k, "Tienda", C["accent"], C["card"])
    cols = 2
    pad, gap = int(40 * k), int(30 * k)
    cw = (W - 2 * pad - gap) // cols
    ch = int(cw * 1.25)
    prices = ["120", "45", "990", "300", "15", "560"]
    names = ["Espada", "Pocion", "Escudo", "Arco", "Gema", "Casco"]
    palette = [C["sky"], C["bad"], C["stone"], C["earth"], C["accent"], C["warn"]]
    for i in range(6):
        r_, c_ = divmod(i, cols)
        x = pad + c_ * (cw + gap)
        y = h + int(40 * k) + r_ * (ch + gap)
        if y + ch > H - int(120 * k):
            break
        rr(d, [x, y, x + cw, y + ch], int(26 * k), C["card"], (210, 214, 224))
        d.rounded_rectangle([x + int(20 * k), y + int(20 * k), x + cw - int(20 * k), y + int(20 * k) + int(cw * 0.6)],
                            radius=int(18 * k), fill=palette[i])
        d.text((x + int(24 * k), y + int(cw * 0.6) + int(44 * k)), names[i], font=font(42 * k), fill=C["ink"])
        by = y + ch - int(110 * k)
        button(d, [x + int(20 * k), by, x + cw - int(20 * k), by + int(80 * k)], f"{prices[i]} oro",
               font(36 * k), C["accent"], C["card"], int(16 * k))
    rr(d, [0, H - int(110 * k), W, H], 0, C["ink"])
    ctext(d, W / 2, H - int(55 * k), "Oro: 1 250", font(40 * k), C["card"])


def main_menu(d, W, H, k):
    vgrad(d, W, H, (20, 40, 80), (5, 8, 18))
    ctext(d, W / 2, H * 0.25, "AURORA", font(150 * k), C["fg"])
    ctext(d, W / 2, H * 0.25 + 130 * k, "Cronicas del puerto", font(44 * k), C["muted"])
    bw, bh, gap = int(W * 0.22), int(96 * k), int(34 * k)
    y = int(H * 0.5)
    for i, lab in enumerate(["Nueva partida", "Continuar", "Opciones", "Salir"]):
        color = C["accent"] if i == 0 else C["panel"]
        x0 = (W - bw) // 2
        button(d, [x0, y + i * (bh + gap), x0 + bw, y + i * (bh + gap) + bh], lab, font(42 * k), color, C["fg"],
               int(20 * k))


def dialog(d, W, H, k):
    vgrad(d, W, H, (110, 170, 220), (60, 110, 70))
    # Un personaje de referencia (silueta simple)
    cx, base = int(W * 0.5), int(H * 0.62)
    d.ellipse([cx - 90 * k, base - 420 * k, cx + 90 * k, base - 240 * k], fill=(40, 40, 60))
    d.rounded_rectangle([cx - 130 * k, base - 240 * k, cx + 130 * k, base + 40 * k], radius=int(60 * k),
                        fill=(60, 60, 90))
    bh = int(H * 0.28)
    by = H - bh - int(40 * k)
    bx0, bx1 = int(W * 0.06), int(W * 0.94)
    rr(d, [bx0, by, bx1, by + bh], int(30 * k), (16, 18, 28), C["line"])
    rr(d, [bx0 + int(40 * k), by - int(36 * k), bx0 + int(340 * k), by + int(20 * k)], int(18 * k), C["accent"])
    ctext(d, bx0 + int(190 * k), by - int(8 * k), "Capitana Ilse", font(40 * k), C["fg"])
    lines = ["El puente cedio durante la tormenta.", "Necesitamos la llave del faro antes del amanecer."]
    for i, ln in enumerate(lines):
        d.text((bx0 + int(50 * k), by + int(50 * k) + i * int(56 * k)), ln, font=font(40 * k), fill=C["fg"])
    cy = by + bh - int(90 * k)
    bw = int((bx1 - bx0 - int(120 * k)) / 2)
    button(d, [bx0 + int(40 * k), cy, bx0 + int(40 * k) + bw, cy + int(70 * k)], "Ir al faro", font(36 * k),
           C["accent"], C["fg"], int(16 * k))
    button(d, [bx1 - int(40 * k) - bw, cy, bx1 - int(40 * k), cy + int(70 * k)], "Preguntar", font(36 * k),
           C["panel"], C["fg"], int(16 * k))


def messages(d, W, H, k):
    d.rectangle([0, 0, W, H], fill=C["light"])
    h = header(d, W, k, "Mensajes", C["ink"], C["card"])
    row = int(170 * k)
    for i in range(int((H - h) / row)):
        y = h + i * row
        d.rectangle([0, y, W, y + row], fill=C["card"] if i % 2 == 0 else (248, 249, 252))
        ax, ar = int(70 * k), int(44 * k)
        d.ellipse([ax, y + row / 2 - ar, ax + 2 * ar, y + row / 2 + ar], fill=palette_pick(i))
        tx = ax + 2 * ar + int(36 * k)
        d.text((tx, y + int(34 * k)), f"Jugador {i + 1}", font=font(40 * k), fill=C["ink"])
        d.rounded_rectangle([tx, y + int(98 * k), tx + int(W * 0.5), y + int(118 * k)], radius=int(8 * k),
                            fill=(200, 205, 215))
        d.text((W - int(150 * k), y + int(34 * k)), f"{(i % 12) + 1}:{(i * 7) % 60:02d}", font=font(30 * k),
               fill=C["muted"])
        if i % 3 == 0:
            d.ellipse([W - int(70 * k), y + row / 2 - int(12 * k), W - int(46 * k), y + row / 2 + int(12 * k)],
                      fill=C["accent"])
        d.line([(tx, y + row - 1), (W, y + row - 1)], fill=(225, 228, 235), width=2)


def palette_pick(i: int):
    return [C["sky"], C["earth"], C["stone"], C["warn"], C["good"]][i % 5]


def profile(d, W, H, k):
    vgrad(d, W, H, (30, 40, 70), C["bg"])
    cx = W // 2
    r = int(170 * k)
    cy = int(H * 0.16)
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=C["accent"], outline=C["fg"], width=max(2, int(8 * k)))
    ctext(d, cx, cy, "JG", font(100 * k), C["fg"])
    ctext(d, cx, int(H * 0.16) + r + int(70 * k), "Jugador Gris", font(60 * k), C["fg"])
    ctext(d, cx, int(H * 0.16) + r + int(140 * k), "Nivel 34 - Gremio Aurora", font(38 * k), C["muted"])
    sy = int(H * 0.45)
    sw = (W - 2 * int(60 * k) - 2 * int(30 * k)) // 3
    for i, (lab, val) in enumerate([("Victorias", "218"), ("Horas", "96"), ("Racha", "12")]):
        x = int(60 * k) + i * (sw + int(30 * k))
        rr(d, [x, sy, x + sw, sy + int(230 * k)], int(26 * k), C["panel"], C["line"])
        ctext(d, x + sw / 2, sy + int(85 * k), val, font(70 * k), C["fg"])
        ctext(d, x + sw / 2, sy + int(180 * k), lab, font(32 * k), C["muted"])
    ay = sy + int(300 * k)
    d.text((int(60 * k), ay), "Logros", font=font(48 * k), fill=C["fg"])
    cell = int(170 * k)
    for i in range(8):
        x = int(60 * k) + (i % 4) * (cell + int(30 * k))
        y = ay + int(90 * k) + (i // 4) * (cell + int(30 * k))
        rr(d, [x, y, x + cell, y + cell], int(24 * k), C["panel"], C["line"])
        col = palette_pick(i) if i % 3 else C["muted"]
        d.ellipse([x + cell * 0.25, y + cell * 0.25, x + cell * 0.75, y + cell * 0.75], fill=col)
    tab_bar(d, W, H, k, ["Inicio", "Mapa", "Perfil", "Ajustes"], 2, C["panel"], C["muted"], C["accent"])


def pause_background(d, W, H, k):
    # Fondo de "juego" que queda oscurecido bajo el menu de pausa.
    vgrad(d, W, H, (70, 120, 90), (40, 60, 50))
    d.polygon([(0, H * 0.8), (W * 0.3, H * 0.55), (W * 0.6, H * 0.75), (W, H * 0.6), (W, H), (0, H)],
              fill=(30, 50, 40))


def pause_panel(d, W, H, k):
    pw, ph = int(W * 0.36), int(H * 0.7)
    px, py = (W - pw) // 2, (H - ph) // 2
    rr(d, [px, py, px + pw, py + ph], int(30 * k), C["panel"], C["line"])
    ctext(d, W / 2, py + int(90 * k), "Pausa", font(72 * k), C["fg"])
    bw, bh, gap = int(pw * 0.72), int(90 * k), int(34 * k)
    x0 = px + (pw - bw) // 2
    for i, lab in enumerate(["Continuar", "Opciones", "Salir al menu"]):
        y = py + int(200 * k) + i * (bh + gap)
        button(d, [x0, y, x0 + bw, y + bh], lab, font(40 * k), C["accent"] if i == 0 else C["bg"], C["fg"],
               int(20 * k))


DRAW = {
    "login": login,
    "settings": settings,
    "inventory": inventory,
    "hud": hud,
    "shop": shop,
    "main_menu": main_menu,
    "dialog": dialog,
    "messages": messages,
    "profile": profile,
}


def render(case_id: str, W: int, H: int, screen: str) -> Image.Image:
    k = min(W, H) / 1080
    img = Image.new("RGB", (W, H), C["bg"])
    d = ImageDraw.Draw(img)
    if screen == "pause":
        pause_background(d, W, H, k)
        img = Image.blend(img, Image.new("RGB", (W, H), (0, 0, 0)), 0.55)
        d = ImageDraw.Draw(img)
        pause_panel(d, W, H, k)
    else:
        DRAW[screen](d, W, H, k)
    return img


def main() -> None:
    for case_id, W, H, screen in CASES:
        out = ROOT / case_id / "mockup.png"
        out.parent.mkdir(parents=True, exist_ok=True)
        render(case_id, W, H, screen).save(out, format="PNG", optimize=False)
        print(f"{out.relative_to(ROOT)}  {W}x{H}")


if __name__ == "__main__":
    main()
