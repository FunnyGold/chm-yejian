from PIL import Image, ImageDraw
import os

S = 1024          # 超采样
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

DL, DR, DT, DB = int(S*0.06), int(S*0.94), int(S*0.06), int(S*0.94)
R = int(S*0.19)

# 背景：竖向渐变
bg = Image.new("RGB", (S, S), (22, 50, 79))
bd = ImageDraw.Draw(bg)
top = (22, 50, 79)
bot = (43, 108, 176)
for y in range(S):
    t = y / (S - 1)
    c = tuple(int(top[i] + (bot[i] - top[i]) * t) for i in range(3))
    bd.line([(0, y), (S, y)], fill=c)

mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle([DL, DT, DR, DB], radius=R, fill=255)
img.paste(bg, (0, 0), mask)

# 页面
px0, py0, px1, py1 = int(S*0.24), int(S*0.14), int(S*0.76), int(S*0.86)
fold = int(S*0.16)
page = Image.new("L", (S, S), 0)
pd = ImageDraw.Draw(page)
pd.rounded_rectangle([px0, py0, px1, py1], radius=int(S*0.035), fill=255)
img.paste((255, 255, 255), (0, 0), page)

# 右上折角（盖掉三角形区域）
foldmask = Image.new("L", (S, S), 0)
fd = ImageDraw.Draw(foldmask)
fd.polygon([(px1 - fold, py0), (px1, py0), (px1, py0 + fold)], fill=255)
img.paste((222, 232, 243), (0, 0), foldmask)

# 折角描边
d.line([(px1 - fold, py0), (px1 - fold, py0 + fold - 2), (px1 - 2, py0 + fold)],
       fill=(176, 195, 214), width=int(S*0.008), joint="curve")

# 文字线
line_c = (108, 133, 158)
w_line = int(S*0.030)
for i, (y, frac) in enumerate(zip([0.44, 0.55, 0.66, 0.77], [0.62, 0.70, 0.50, 0.64])):
    x1 = px0 + int((px1 - px0) * 0.10)
    x2 = x1 + int((px1 - px0) * 0.80 * frac)
    d.rounded_rectangle([x1, int(S*y), x2, int(S*y) + w_line],
                        radius=w_line // 2, fill=line_c if i < 3 else (160, 176, 192))

# 金色书签带（左上）
bm_w = int(S*0.055)
bm_x = px0 + int((px1 - px0) * 0.16)
d.rectangle([bm_x, py0, bm_x + bm_w, py0 + int(S*0.17)], fill=(232, 178, 58))
d.polygon([(bm_x, py0 + int(S*0.17)),
           (bm_x + bm_w // 2, py0 + int(S*0.135)),
           (bm_x + bm_w, py0 + int(S*0.17))], fill=(255, 255, 255))

out = os.path.join(os.path.dirname(__file__), "app.ico")
sizes = [(256, 256), (128, 128), (64, 64), (48, 48), (32, 32), (24, 24), (16, 16)]
base = img.resize((256, 256), Image.LANCZOS)
base.save(out, format="ICO", sizes=sizes)
print("icon:", out, os.path.getsize(out), "bytes")

# 预览 PNG（供查看）
prev = img.resize((256, 256), Image.LANCZOS)
prev.save(os.path.join(os.path.dirname(__file__), "app_icon_preview.png"))
print("preview written")
