"""Check the PDF captured by StudioWorkflow in OC_REPORT_DIR."""
import os
from pathlib import Path
import pymupdf
from PIL import Image
import zxingcpp

root = Path(os.environ["OC_REPORT_DIR"])
elapsed, expected = (root / "print.log").read_text().split()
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
    assert code and code.text == "https://example.test/api/v1/qr/" + expected
    print("A5 landscape, images, embedded fonts, link and dynamic QR passed", elapsed, "ms for queue drain")
