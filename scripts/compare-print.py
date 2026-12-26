"""Compare synthetic publications only. Input paths never appear in the report."""
from pathlib import Path
import sys
from math import hypot
import pymupdf as pdf
from PIL import Image, ImageChops, ImageStat


def image_placements(page):
    # Compare pixels, placement, effective resolution and orientation independently of object numbering.
    return sorted((img['width'], img['height'], img['bbox'], img['transform'], img['colorspace'])
                  for img in page.get_image_info())


def compare(left, right, dpi=144):
    a, b = Path(left), Path(right)
    # Dynamic QR values differ across isolated databases. Compare those independently
    # with inspect-print.py and exclude only their exact image bounds here.
    dynamic = a.name == "print.sample"
    with pdf.open(a, filetype="pdf") as before, pdf.open(b, filetype="pdf") as after:
        assert len(before) == len(after) > 0
        peaks, errors, ppi, dimensions = [], [], [], set()
        for original, result in zip(before, after):
            assert original.rect == result.rect
            assert original.get_text("words") == result.get_text("words")
            assert image_placements(original) == image_placements(result)
            assert sorted((link.get("uri"), tuple(link["from"])) for link in original.get_links()) == sorted(
                (link.get("uri"), tuple(link["from"])) for link in result.get_links())
            for img in result.get_image_info():
                a0, b0, c0, d0, _, _ = img["transform"]
                ppi.extend((72 * img["width"] / hypot(a0, b0), 72 * img["height"] / hypot(c0, d0)))
                dimensions.add((img["width"], img["height"]))
            for page in (original, result):
                assert all(page.parent.extract_font(f[0])[3] for f in page.get_fonts())
            def render(page):
                raster = page.get_pixmap(dpi=dpi, colorspace=pdf.csRGB)
                return Image.frombytes("RGB", (raster.width, raster.height), raster.samples)
            delta = ImageChops.difference(render(original), render(result))
            if dynamic:
                boxes = [pdf.Rect(img["bbox"]) for img in original.get_image_info() if img["bbox"][1] > original.rect.height * .4]
                assert len(boxes) == 1
                delta.paste((0, 0, 0), tuple((boxes[0] * pdf.Matrix(dpi/72, dpi/72)).irect))
            peaks.append(max(high for low, high in delta.getextrema()))
            errors.append(max(ImageStat.Stat(delta).mean))
        print(len(before), "pages", dpi, "dpi", a.stat().st_size, b.stat().st_size,
              "bytes, max channel error", max(peaks), "worst page MAE", max(errors))
        if ppi:
            print("embedded pixels", sorted(dimensions), "placed PPI range", round(min(ppi), 1), round(max(ppi), 1))
        assert max(peaks) == 0, "Investigate raster difference"


if __name__ == "__main__":
    compare(*sys.argv[1:3])
