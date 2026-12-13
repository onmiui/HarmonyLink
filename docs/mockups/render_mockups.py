"""Render UI mockups for NekoHua so the layout can be confirmed before coding it."""
from PIL import Image, ImageDraw, ImageFont
from pathlib import Path

OUT = Path(r'E:\DeepSeek\开发\nekohua\docs\mockups')
OUT.mkdir(parents=True, exist_ok=True)

YAHEI = r'C:\Windows\Fonts\msyh.ttc'
SEGOE = r'C:\Windows\Fonts\segoeui.ttf'
SEGOE_BOLD = r'C:\Windows\Fonts\segoeuib.ttf'


def font(size, bold=False, cn=False):
    if cn:
        return ImageFont.truetype(YAHEI, size)
    return ImageFont.truetype(SEGOE_BOLD if bold else SEGOE, size)


INK = (32, 32, 32)
SUB = (110, 110, 110)
LINE = (226, 226, 226)
ACCENT = (0, 103, 192)
ACCENT_SOFT = (229, 240, 250)
OK = (16, 124, 16)
WHITE = (255, 255, 255)
PAGE = (237, 237, 237)


def rr(d, box, r, fill=None, outline=None, width=1):
    d.rounded_rectangle(box, radius=r, fill=fill, outline=outline, width=width)


def text(d, xy, s, f, fill=INK, anchor='la'):
    d.text(xy, s, font=f, fill=fill, anchor=anchor)


def phone_glyph(d, cx, cy, scale=1.0, color=ACCENT):
    w, h = int(16 * scale), int(26 * scale)
    rr(d, (cx - w // 2, cy - h // 2, cx + w // 2, cy + h // 2), 4, fill=None, outline=color, width=2)
    d.line((cx - 3, cy + h // 2 - 4, cx + 3, cy + h // 2 - 4), fill=color, width=2)


def folder_glyph(d, x, y, color=SUB):
    d.line((x, y + 2, x, y + 12), fill=color, width=2)
    d.line((x, y + 2, x + 5, y + 2), fill=color, width=2)
    d.line((x + 5, y + 2, x + 7, y + 4), fill=color, width=2)
    d.line((x + 7, y + 4, x + 13, y + 4), fill=color, width=2)
    d.line((x + 13, y + 4, x + 13, y + 12), fill=color, width=2)
    d.line((x + 13, y + 12, x, y + 12), fill=color, width=2)


def gear(d, cx, cy, color=SUB):
    d.ellipse((cx - 7, cy - 7, cx + 7, cy + 7), outline=color, width=2)
    d.ellipse((cx - 2, cy - 2, cx + 2, cy + 2), fill=color)


def window_shell(w, h):
    img = Image.new('RGB', (w, h), PAGE)
    d = ImageDraw.Draw(img)
    rr(d, (28, 24, w - 28, h - 24), 12, fill=WHITE, outline=(214, 214, 214))
    text(d, (56, 44), 'NekoHua', font(17, bold=True, cn=True), INK)
    text(d, (150, 47), 'Windows 与鸿蒙  文件互传', font(11, cn=True), SUB)
    # window buttons
    for i, gx in enumerate((w - 118, w - 84, w - 50)):
        if i == 2:
            d.line((gx - 5, 51, gx + 5, 61), fill=SUB, width=2)
            d.line((gx + 5, 51, gx - 5, 61), fill=SUB, width=2)
        elif i == 1:
            d.rectangle((gx - 6, 52, gx + 6, 60), outline=SUB, width=2)
        else:
            d.line((gx - 5, 60, gx + 5, 60), fill=SUB, width=2)
    d.line((28, 80, w - 28, 80), fill=LINE, width=1)
    return img, d


def status_row(d, x, y, right_button='停止发现'):
    d.ellipse((x, y + 4, x + 8, y + 12), fill=(24, 160, 88))
    text(d, (x + 16, y), '已就绪 · 192.168.3.57 · 发现已开启', font(12, cn=True), (60, 60, 60))
    bw = 78
    bx = 950 - bw
    rr(d, (bx, y - 6, bx + bw, y + 22), 14, fill=None, outline=(200, 200, 200))
    text(d, (bx + bw / 2, y + 8), right_button, font(11, cn=True), (70, 70, 70), anchor='mm')


def device_card(d, x, y, w, h, name, meta, online=True, filled=True):
    if filled:
        rr(d, (x, y, x + w, y + h), 10, fill=(252, 252, 252), outline=LINE)
    else:
        for seg in ((x, x + w),):
            d.line((x, y + h / 2, x + 18, y + h / 2), fill=LINE, width=1)
            d.line((x + w - 18, y + h / 2, x + w, y + h / 2), fill=LINE, width=1)
    cx = x + 28
    cy = y + 34
    d.ellipse((cx - 20, cy - 20, cx + 20, cy + 20), fill=ACCENT_SOFT)
    phone_glyph(d, cx, cy, 1.0, ACCENT)
    text(d, (x + 60, y + 18), name, font(14, bold=True, cn=True), INK)
    d.ellipse((x + 60, y + 44, x + 66, y + 50), fill=(24, 160, 88) if online else (170, 170, 170))
    text(d, (x + 72, y + 40), meta, font(10, cn=True), SUB)
    if filled:
        bw, bh = 84, 26
        bx, by = x + w - bw - 14, y + h - bh - 14
        rr(d, (bx, by, bx + bw, by + bh), 13, fill=ACCENT)
        text(d, (bx + bw / 2, by + bh / 2), '发送文件', font(11, cn=True), WHITE, anchor='mm')


def dashed_rect(d, box, r=10, color=(205, 205, 205), dash=8, gap=6):
    x0, y0, x1, y1 = box
    # top / bottom
    for y in (y0, y1):
        x = x0 + r
        while x < x1 - r:
            d.line((x, y, min(x + dash, x1 - r), y), fill=color, width=1)
            x += dash + gap
    # left / right
    for x in (x0, x1):
        y = y0 + r
        while y < y1 - r:
            d.line((x, y, x, min(y + dash, y1 - r)), fill=color, width=1)
            y += dash + gap
    # corners: approximate with arcs
    d.arc((x0, y0, x0 + 2 * r, y0 + 2 * r), 180, 270, fill=color, width=1)
    d.arc((x1 - 2 * r, y0, x1, y0 + 2 * r), 270, 360, fill=color, width=1)
    d.arc((x0, y1 - 2 * r, x0 + 2 * r, y1), 90, 180, fill=color, width=1)
    d.arc((x1 - 2 * r, y1 - 2 * r, x1, y1), 0, 90, fill=color, width=1)


def transfer_row(d, x, y, w, name, meta, frac, state, done=False):
    text(d, (x, y), name, font(12, cn=True), INK if not done else (90, 90, 90))
    if done:
        d.line((x + w - 52, y + 6, x + w - 47, y + 11), fill=OK, width=2)
        d.line((x + w - 47, y + 11, x + w - 39, y + 1), fill=OK, width=2)
        text(d, (x + w, y), state, font(11, cn=True), OK, anchor='ra')
    else:
        text(d, (x + w, y), state, font(11, cn=True), SUB, anchor='ra')
    bar_y = y + 22
    rr(d, (x, bar_y, x + w, bar_y + 4), 2, fill=(233, 233, 233))
    if frac > 0:
        rr(d, (x, bar_y, x + max(6, int(w * frac)), bar_y + 4), 2, fill=OK if done else ACCENT)
    text(d, (x, y + 32), meta, font(10, cn=True), (132, 132, 132))


def drop_zone(d, x, y, w, h, hint='把文件拖到这里，或点击选择文件'):
    rr(d, (x, y, x + w, y + h), 10, fill=(250, 250, 250))
    dashed_rect(d, (x, y, x + w, y + h), 10)
    text(d, (x + w / 2, y + 26), hint, font(13, cn=True), (70, 70, 70), anchor='mm')
    text(d, (x + w / 2, y + 48), '支持图片、视频、文档，可多选；也会接住手机分享过来的文件', font(10, cn=True), (140, 140, 140), anchor='mm')


def footer(d, x, y, w):
    folder_glyph(d, x, y - 1)
    text(d, (x + 20, y - 3), '保存到  下载\\NekoHua', font(11, cn=True), (90, 90, 90))
    text(d, (x + w, y - 3), '配置防火墙', font(11, cn=True), ACCENT, anchor='ra')


def mock_a():
    W, H = 1040, 700
    img, d = window_shell(W, H)
    status_row(d, 56, 104)
    text(d, (56, 138), '附近设备', font(11, cn=True), (120, 120, 120))
    cards = [('Pura 70 Pro', '鸿蒙 4.2 · 刚刚活跃'), ('MatePad 11.5', '鸿蒙 4.2 · 30 秒前'), ('', '', True)]
    cw, ch, gap = 292, 116, 16
    for i, (name, meta, *_) in enumerate(cards):
        x = 56 + i * (cw + gap)
        if name:
            device_card(d, x, 160, cw, ch, name, meta)
        else:
            device_card(d, x, 160, cw, ch, '', '', filled=False)
    text(d, (56 + 2 * (cw + gap) + 40, 208), '没有更多设备', font(11, cn=True), (150, 150, 150))
    text(d, (56 + 2 * (cw + gap) + 40, 228), '打开手机「华为分享」', font(10, cn=True), (170, 170, 170))

    text(d, (56, 300), '最近传输', font(11, cn=True), (120, 120, 120))
    rr(d, (56, 322, 984, 470), 10, fill=(252, 252, 252), outline=LINE)
    transfer_row(d, 76, 336, 888, 'IMG_20261213_041233.jpg', '1.8 MB · 12.4 MB/s', 0.62, '接收中 62%')
    d.line((76, 384, 964, 384), fill=(240, 240, 240))
    transfer_row(d, 76, 392, 888, '旅行视频.mp4', '218 MB', 1.0, '已完成', done=True)
    

    drop_zone(d, 56, 496, 928, 78)
    footer(d, 56, 604, 928)
    text(d, (56, 626), '状态：等待手机发送 / 选择设备发送文件', font(10, cn=True), (150, 150, 150))
    img.save(OUT / 'ui-a.png')
    return 'ui-a.png'


def mock_b():
    W, H = 1040, 700
    img, d = window_shell(W, H)
    status_row(d, 56, 104)
    text(d, (56, 138), '附近设备', font(11, cn=True), (120, 120, 120))
    # left column list
    rr(d, (56, 160, 470, 520), 10, fill=(252, 252, 252), outline=LINE)
    rows = [('Pura 70 Pro', '鸿蒙 4.2 · 可发送', True), ('MatePad 11.5', '鸿蒙 4.2 · 可发送', True)]
    y = 176
    for name, meta, online in rows:
        d.ellipse((76, y + 6, 112, y + 42), fill=ACCENT_SOFT)
        phone_glyph(d, 94, y + 24, 0.8)
        text(d, (124, y + 6), name, font(13, bold=True, cn=True))
        text(d, (124, y + 26), meta, font(10, cn=True), SUB)
        bw = 66
        rr(d, (400, y + 12, 400 + bw, y + 38), 13, fill=None, outline=ACCENT)
        text(d, (400 + bw / 2, y + 25), '发送', font(11, cn=True), ACCENT, anchor='mm')
        y += 62
        d.line((76, y - 12, 450, y - 12), fill=(240, 240, 240))
    text(d, (76, y + 8), '没有更多设备，打开手机华为分享', font(10, cn=True), (160, 160, 160))

    # right: queue
    text(d, (500, 138), '传输队列', font(11, cn=True), (120, 120, 120))
    rr(d, (500, 160, 984, 520), 10, fill=(252, 252, 252), outline=LINE)
    transfer_row(d, 520, 180, 444, 'IMG_20261213_041233.jpg', '1.8 MB · 12.4 MB/s', 0.62, '接收中 62%')
    d.line((520, 234, 964, 234), fill=(240, 240, 240))
    transfer_row(d, 520, 250, 444, '旅行视频.mp4', '218 MB', 1.0, '已完成', done=True)
    d.line((520, 304, 964, 304), fill=(240, 240, 240))
    transfer_row(d, 520, 320, 444, '设计稿.pdf', '8.4 MB', 0.0, '等待对方确认')

    drop_zone(d, 56, 540, 928, 70)
    footer(d, 56, 636, 928)
    img.save(OUT / 'ui-b.png')
    return 'ui-b.png'


print(mock_a())
print(mock_b())

