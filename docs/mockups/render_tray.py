"""Render the tray-popup UI mockups (Huawei PC Manager style) with PIL.

Output: docs/mockups/tray-main.png, docs/mockups/tray-settings.png
"""
from __future__ import annotations

from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

FONT = "C:/Windows/Fonts/msyh.ttc"
FONT_BD = "C:/Windows/Fonts/msyhbd.ttc"
FONT_ICON = "C:/Windows/Fonts/seguisym.ttf"

INK = (31, 35, 40)
SUB = (138, 144, 153)
LINE = (233, 235, 238)
ACCENT = (10, 89, 247)
GREEN = (46, 160, 88)
CARD = (255, 255, 255)
CANVAS = (242, 243, 245)
INSET = (247, 248, 250)


def font(size, bold=False):
    return ImageFont.truetype(FONT_BD if bold else FONT, size)


def icon(text, size):
    return ImageFont.truetype(FONT_ICON, size)


def rrect(d, box, radius, fill=None, outline=None, width=1):
    d.rounded_rectangle(box, radius=radius, fill=fill, outline=outline, width=width)


def dot(d, x, y, r, color):
    d.ellipse((x - r, y - r, x + r, y + r), fill=color)


def gear(d, cx, cy, r=8, color=(120, 126, 134)):
    d.text((cx - r - 1, cy - r - 3), "\u2699", font=ImageFont.truetype(FONT_ICON, r * 2 + 4), fill=color)


def phone(d, cx, cy, color=ACCENT):
    rrect(d, (cx - 8, cy - 12, cx + 8, cy + 12), 4, outline=color, width=2)
    d.line((cx - 4, cy + 6, cx + 4, cy + 6), fill=color, width=2)


def progress(d, x0, y0, x1, color=ACCENT, h=6, value=1.0, track=(226, 229, 233)):
    rrect(d, (x0, y0, x1, y0 + h), h // 2, fill=track)
    if value > 0:
        rrect(d, (x0, y0, x0 + max(h, int((x1 - x0) * value)), y0 + h), h // 2, fill=color)


def popup(d, x, y, w, h):
    rrect(d, (x, y, x + w, y + h), 18, fill=CARD)
    # drop shadow is approximated by the canvas padding


def header(d, x, y, w, status="已就绪", sub="正在寻找附近的设备"):
    dot(d, x + 14, y + 6, 4, GREEN)
    d.text((x + 24, y - 6), status, font=font(13, True), fill=INK)
    # gear button on the right
    rrect(d, (x + w - 40, y - 12, x + w - 8, y + 20), 16, fill=INSET)
    gear(d, x + w - 24, y + 4, 8)


def device_card(d, x, y, w, name, meta, ready=True, hot=False):
    h = 64
    rrect(d, (x, y, x + w, y + h), 12, fill=INSET if not hot else (238, 243, 255))
    rrect(d, (x + 10, y + 12, x + 50, y + 52), 10, fill=(226, 238, 255))
    phone(d, x + 30, y + 32, ACCENT)
    d.text((x + 62, y + 12), name, font=font(13, True), fill=INK)
    dot(d, x + 66, y + 40, 3, GREEN if ready else (200, 203, 208))
    d.text((x + 74, y + 32), meta, font=font(11), fill=SUB)
    bw = 62
    rrect(d, (x + w - bw - 12, y + 20, x + w - 12, y + 44), 12,
          fill=ACCENT if ready else INSET, outline=None if ready else LINE)
    d.text((x + w - bw - 12 + 17, y + 24), "发送", font=font(12, True),
           fill=(255, 255, 255) if ready else SUB)


def transfer_row(d, x, y, name, pct, meta, done=False, waiting=False, w=300):
    d.text((x, y), name, font=font(12, True), fill=INK)
    label = "完成" if done else ("等待对方确认" if waiting else f"{pct}%")
    color = GREEN if done else SUB
    tw = d.textlength(label, font=font(11))
    d.text((x + w - tw, y + 2), label, font=font(11), fill=color)
    if done:
        d.text((x + w - tw - 16, y + 1), "\u2713", font=icon("\u2713", 11),
               fill=(40, 150, 80) if color is GREEN else SUB)
    progress(d, x, y + 20, x + w, color=GREEN if done else ACCENT,
             value=1.0 if done else (0.0 if waiting else pct / 100))
    d.text((x, y + 31), meta, font=font(10), fill=SUB)


def drop(d, x, y, w, h):
    rrect(d, (x, y, x + w, y + h), 12, fill=(250, 250, 251), outline=(225, 228, 233))
    d.text((x + w / 2 - 6 * 11, y + 12), "把文件拖到这里，或点击选择文件", font=font(12), fill=(74, 80, 88))
    d.text((x + w / 2 - 5 * 12, y + 32), "也可以接收手机分享过来的文件", font=font(10), fill=SUB)


def footer(d, x, y, w, path):
    # folder glyph
    d.rectangle((x, y + 3, x + 5, y + 5), fill=(90, 96, 104))
    d.polygon([(x, y + 3), (x + 3, y), (x + 7, y)], fill=(90, 96, 104))
    d.rectangle((x + 1, y + 6, x + 11, y + 13), outline=(90, 96, 104), width=1)
    d.text((x + 16, y), "保存到", font=font(11), fill=SUB)
    d.text((x + 56, y), path, font=font(11), fill=(74, 80, 88))


def main_mockup(w=372, h=560):
    img = Image.new("RGB", (w + 80, h + 96), CANVAS)
    d = ImageDraw.Draw(img)
    x, y = 40, 30
    popup(d, x, y, w, h)

    px = x + 14
    pw = w - 28
    header(d, px, y + 22, pw)

    d.text((px, y + 52), "附近设备", font=font(11, True), fill=SUB)
    device_card(d, px, y + 70, pw, "Pura 70 Pro", "鸿蒙 4.2 · 刚刚", True, True)
    device_card(d, px, y + 142, pw, "MatePad 11.5", "鸿蒙 4.2 · 2 分钟前", True)
    d.text((px, y + 216), "没有更多设备？打开手机「华为分享」", font=font(10), fill=SUB)

    d.text((px, y + 246), "最近传输", font=font(11, True), fill=SUB)
    rrect(d, (px, y + 264, px + pw, y + 376), 12, fill=INSET)
    transfer_row(d, px + 12, y + 276, "IMG_20261213_041233.jpg", 62,
                 "1.8 MB · 12.4 MB/s · 接收中", w=pw - 24)
    d.line((px + 12, y + 320, px + pw - 12, y + 320), fill=LINE, width=1)
    transfer_row(d, px + 12, y + 330, "旅行视频.mp4", 100,
                 "218 MB · 已完成", done=True, w=pw - 24)

    drop(d, px, y + 392, pw, 62)
    d.line((px, y + 470, px + pw, y + 470), fill=LINE, width=1)
    footer(d, px, y + 486, pw, "D:\\Downloads\\NekoHua")
    d.text((px, y + 520), "状态：等待手机发送 / 选择设备发送", font=font(10), fill=SUB)

    d.text((x, y + h + 14), "① 托盘小窗（点击托盘图标弹出）", font=font(11), fill=SUB)
    return img


def settings_mockup(w=372, h=560):
    img = Image.new("RGB", (w + 80, h + 96), CANVAS)
    d = ImageDraw.Draw(img)
    x, y = 40, 30
    popup(d, x, y, w, h)
    px = x + 14
    pw = w - 28

    # header with back arrow + title
    d.text((px, y + 16), "\u2039", font=font(22), fill=INK)
    d.text((px + 18, y + 20), "设置", font=font(14, True), fill=INK)

    # display name
    d.text((px, y + 64), "本机显示名称", font=font(11, True), fill=SUB)
    rrect(d, (px, y + 82, px + pw, y + 118), 10, fill=INSET, outline=LINE)
    d.text((px + 12, y + 90), "NekoHua", font=font(12), fill=INK)
    d.text((px, y + 124), "手机「华为分享」里看到的电脑名称", font=font(10), fill=SUB)

    # save folder
    d.text((px, y + 158), "接收文件保存位置", font=font(11, True), fill=SUB)
    rrect(d, (px, y + 176, px + pw - 64, y + 212), 10, fill=INSET, outline=LINE)
    d.text((px + 12, y + 184), "D:\\Downloads\\NekoHua", font=font(12), fill=INK)
    rrect(d, (px + pw - 58, y + 176, px + pw, y + 212), 10, fill=(238, 243, 255))
    d.text((px + pw - 46, y + 184), "更改", font=font(12), fill=ACCENT)

    # autostart
    d.text((px, y + 242), "登录时自动启动", font=font(11, True), fill=SUB)
    d.text((px, y + 262), "登录 Windows 后在托盘常驻", font=font(10), fill=SUB)
    # toggle on
    rrect(d, (px + pw - 44, y + 252, px + pw, y + 276), 12, fill=ACCENT)
    dot(d, px + pw - 12, y + 264, 9, (255, 255, 255))

    d.text((px, y + 306), "其他", font=font(11, True), fill=SUB)
    rrect(d, (px, y + 324, px + pw, y + 372), 12, fill=INSET)
    d.text((px + 12, y + 334), "端口 5684", font=font(12), fill=INK)
    d.text((px + 12, y + 352), "华为分享固定端口，被占用时自动重试", font=font(10), fill=SUB)
    rrect(d, (px, y + 382, px + pw, y + 430), 12, fill=INSET)
    d.text((px + 12, y + 392), "防火墙规则", font=font(12), fill=INK)
    d.text((px + 12, y + 410), "安装时已自动放行，卸载时自动移除", font=font(10), fill=SUB)

    # primary action
    rrect(d, (px, y + h - 62, px + pw, y + h - 22), 12, fill=ACCENT)
    d.text((px + pw / 2 - 24, y + h - 54), "完成", font=font(13, True), fill=(255, 255, 255))

    d.text((x, y + h + 14), "② 设置页（同一个窗口内切换）", font=font(11), fill=SUB)
    return img


def main():
    out = Path(__file__).resolve().parent
    main_mockup().save(out / "tray-main.png")
    settings_mockup().save(out / "tray-settings.png")
    print("wrote", out / "tray-main.png", out / "tray-settings.png")


if __name__ == "__main__":
    main()
