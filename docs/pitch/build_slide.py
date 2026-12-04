"""Slide giới thiệu WhiteBoardX (1 trang 16:9) → slide.pptx, rồi PowerPoint xuất slide.pdf + slide.png.

Chạy: python build_slide.py  (cần python-pptx; xuất PDF cần Microsoft PowerPoint trên Windows).
Ảnh trong img/ chụp từ app thật (nét viết tay thật → nhận diện → giải / đồ thị / bảng biến thiên).
"""
import subprocess
from pathlib import Path

from pptx import Presentation
from pptx.dml.color import RGBColor
from pptx.enum.shapes import MSO_SHAPE
from pptx.enum.text import MSO_ANCHOR
from pptx.util import Inches, Pt

HERE = Path(__file__).resolve().parent
IMG = HERE / "img"
FONT = "Segoe UI"
# Token màu của app (win-app/Wbx.App/Ui.cs).
PAPER, INK, INK_SOFT = RGBColor(0xFA, 0xFA, 0xF7), RGBColor(0x1F, 0x23, 0x28), RGBColor(0x5B, 0x65, 0x70)
ACCENT, SURFACE, LINE = RGBColor(0x1D, 0x5B, 0xD6), RGBColor(0xFF, 0xFF, 0xFF), RGBColor(0xE3, 0xE5, 0xE8)
MIN_PT = 18  # yêu cầu của BTC

prs = Presentation()
prs.slide_width, prs.slide_height = Inches(13.333), Inches(7.5)
slide = prs.slides.add_slide(prs.slide_layouts[6])
bg = slide.background.fill
bg.solid()
bg.fore_color.rgb = SURFACE


def box(x, y, w, h):
    tb = slide.shapes.add_textbox(Inches(x), Inches(y), Inches(w), Inches(h))
    tf = tb.text_frame
    tf.word_wrap = True
    tf.margin_left = tf.margin_right = tf.margin_top = tf.margin_bottom = 0
    return tf


def para(tf, runs, size, space_before=0, first=False):
    """runs: list of (text, bold, color)."""
    assert size >= MIN_PT, size
    p = tf.paragraphs[0] if first else tf.add_paragraph()
    p.space_before = Pt(space_before)
    p.line_spacing = 1.05
    for text, bold, color in runs:
        r = p.add_run()
        r.text = text
        r.font.name, r.font.size, r.font.bold = FONT, Pt(size), bold
        r.font.color.rgb = color
    return p


# ---------- Trái: thuyết minh ----------
tf = box(0.55, 0.42, 6.0, 6.7)
para(tf, [("WhiteBoardX", True, ACCENT), ("   Đội Nước F trái K", False, INK_SOFT)], 32, first=True)
tf.paragraphs[0].runs[1].font.size = Pt(20)
para(tf, [("Bảng trắng Toán: viết tay là có kết quả", True, INK)], 22)

para(tf, [("Vấn đề", True, ACCENT)], 22, space_before=12)
para(tf, [("Bảng trắng dễ viết nhưng không hiểu Toán; GeoGebra mạnh nhưng phải gõ lệnh. "
           "App AI nước ngoài cần mạng, tốn phí, dễ “bịa” đáp án, không có bảng biến thiên kiểu SGK.", False, INK)], 18)

para(tf, [("Giải pháp và tính năng chính", True, ACCENT)], 22, space_before=12)
para(tf, [("App Windows nhận diện công thức viết tay ngay trên máy, giải bằng máy tính đại số nên chính xác:", False, INK)], 18)
for item in ("Nhận diện công thức viết tay", "Giải phương trình, hệ phương trình",
             "Đồ thị 2D có thanh kéo tham số", "Bảng biến thiên chuẩn SGK"):
    para(tf, [("•  ", True, ACCENT), (item, False, INK)], 18, space_before=3)

para(tf, [("Đối tượng và giá trị", True, ACCENT)], 22, space_before=12)
para(tf, [("Giáo viên, học sinh THCS–THPT, trung tâm luyện thi.", False, INK)], 18)
para(tf, [("Không cần mạng · Không tốn phí API · Chuẩn SGK", True, INK)], 18, space_before=3)

# ---------- Phải: minh họa ----------
panel = slide.shapes.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE, Inches(6.85), Inches(0.42), Inches(6.03), Inches(6.66))
panel.adjustments[0] = 0.04
panel.fill.solid()
panel.fill.fore_color.rgb = PAPER
panel.line.color.rgb = LINE
panel.shadow.inherit = False

X = 7.1


def step(n, text, y):
    badge = slide.shapes.add_shape(MSO_SHAPE.OVAL, Inches(X), Inches(y), Inches(0.36), Inches(0.36))
    badge.fill.solid()
    badge.fill.fore_color.rgb = ACCENT
    badge.line.fill.background()
    btf = badge.text_frame
    btf.margin_left = btf.margin_right = btf.margin_top = btf.margin_bottom = 0
    btf.vertical_anchor = MSO_ANCHOR.MIDDLE
    para(btf, [(str(n), True, SURFACE)], 18, first=True).alignment = 2  # center
    para(box(X + 0.5, y + 0.01, 5.0, 0.4), [(text, True, INK)], 18, first=True)


def pic(name, x, y, w=None, h=None):
    slide.shapes.add_picture(str(IMG / name), Inches(x), Inches(y),
                             Inches(w) if w else None, Inches(h) if h else None)


step(1, "Viết tay trên bảng", 0.62)
pic("viet-tay.png", X, 1.1, w=5.5)
step(2, "AI nhận diện và giải ngay trên máy", 2.12)
pic("giai.png", X, 2.6, h=0.85)
step(3, "Đồ thị và bảng biến thiên chuẩn SGK", 3.6)
pic("do-thi.png", X, 4.45, w=2.25)
pic("bbt.png", X + 2.3, 4.08, h=2.85)
para(box(X, 6.1, 2.2, 0.8), [("Ảnh chụp từ app chạy thật", False, INK_SOFT)], 18, first=True)

out = HERE / "slide.pptx"
prs.save(out)

# Xuất PDF + PNG xem trước bằng PowerPoint (32 = ppSaveAsPDF).
ps = f"""
$pp = New-Object -ComObject PowerPoint.Application
$d = $pp.Presentations.Open('{out}', $true, $false, $false)
$d.SaveAs('{HERE / "slide.pdf"}', 32)
$d.Slides(1).Export('{HERE / "slide.png"}', 'PNG', 1920, 1080)
$d.Close(); $pp.Quit()
"""
subprocess.run(["powershell", "-NoProfile", "-Command", ps], check=True)
print("ok:", out)
