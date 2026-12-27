"""Check the PDF captured by StudioWorkflow in OC_REPORT_DIR."""
import os
from pathlib import Path
import pymupdf
from PIL import Image
import zxingcpp

root = Path(os.environ["OC_REPORT_DIR"])

# CSS converts millimetres to PDF points and the browser rounds page bounds.
# Probe the interior and exterior of each primitive away from antialiased edges.
for size, height in (("A4", 297), ("square", 210)):
    with pymupdf.open(stream=(root / (size + ".sample")).read_bytes(), filetype="pdf") as document:
        assert len(document) == 1
        page = document[0]
        assert abs(page.rect.width * 25.4 / 72 - 210) < 1
        assert abs(page.rect.height * 25.4 / 72 - height) < 1
        assert "2026-02-15" in page.get_text() and "PrivateNote" not in page.get_text()
        raster = page.get_pixmap(dpi=144, colorspace=pymupdf.csRGB)
        def check(x, y, color):
            mm = 144 / 25.4
            sample = raster.pixel(round(x * .21 * mm), round(((height - 210) / 2 + y * .21) * mm))
            assert max(abs(a - b) for a, b in zip(sample, bytes.fromhex(color))) <= 8, (size, x, y, sample, color)
        check(70, 70, "FAF0DE")
        check(110, 225, "207040")
        check(185, 185, "FF9900")  # rotated diamond overlaps ellipse
        check(510, 230, "A02040")
        check(520, 230, "FAF0DE")  # transparent frame and contained square photo
        check(200, 555, "D01050")
        check(108, 637, "FAF0DE")
        check(600, 550, "1144AA")
        check(515, 465, "FAF0DE")
        assert any(abs(line["dir"][1]) > .04 for block in page.get_text("dict")["blocks"]
                   for line in block.get("lines", [])), "Missing rotated text"
        print(size, "static artwork, stacking, clipping, background and rotation passed")
elapsed, expected = (root / "print.log").read_text().split()
with Image.open(root / "scan.sample") as bitmap:
    assert bitmap.format == "PNG"
    code = zxingcpp.read_barcode(bitmap.convert("RGB"))
    assert code and code.text == "https://example.test/qr/" + expected
    print("Standalone QR PNG decoded to the same private scan URL")
with pymupdf.open(stream=(root / "print.sample").read_bytes(), filetype="pdf") as document:
    assert len(document) == 1
    page = document[0]
    assert 593 <= page.rect.width <= 598 and 417 <= page.rect.height <= 423
    assert len(page.get_images()) >= 2
    assert "Chapter ذكرى" in page.get_text(), "Mixed-script text did not survive print"
    assert any(link.get("uri") == "https://example.test/story" for link in page.get_links())
    assert page.get_fonts() and all(document.extract_font(font[0])[3] for font in page.get_fonts())
    raster = page.get_pixmap(dpi=240)
    code = zxingcpp.read_barcode(Image.frombytes("RGB", (raster.width, raster.height), raster.samples))
    assert code and code.text == "https://example.test/qr/" + expected
    print("A5 landscape, images, embedded fonts, link and dynamic QR passed", elapsed, "ms for queue drain")

# An RTL document starts with the physical right (blue) side. Exporting
# only the second page must preserve its left crop and the full scale.
for name, channels in (("pair", [2, 0]), ("half", [0])):
    with pymupdf.open(stream=(root / (name + ".sample")).read_bytes(), filetype="pdf") as document:
        assert len(document) == len(channels)
        for page, channel in zip(document, channels):
            pixels = page.get_pixmap(dpi=96, colorspace=pymupdf.csRGB)
            for fraction in (.06, .5, .94):
                rgb = pixels.pixel(round(pixels.width * fraction), pixels.height // 2)
                assert rgb[channel] > 230 and rgb[2 - channel] < 24
        print(name, "physical panorama crop and scale passed")
