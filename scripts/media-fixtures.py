"""Build the small development files used by FormatFlow. Run in an empty output directory."""
from pathlib import Path
from subprocess import run
import sys
import docx
import pillow_heif
import pymupdf

root = Path(sys.argv[1])
root.mkdir(parents=True, exist_ok=True)
if any(root.iterdir()):
    raise SystemExit("Use an empty folder for synthetic media")

def fixture(source, target, *extra):
    run(["ffmpeg", "-nostdin", "-v", "error", "-f", "lavfi", "-i", source, *extra, str(root / target)], check=True)

for ext in ("png", "jpg", "webp", "mov", "mp4", "webm"):
    fixture("color=c=blue:s=64x64:d=0.25", "photo." + ext, "-frames:v", "1")
for ext in ("mp3", "wav", "m4a", "ogg", "aac"):
    fixture("sine=frequency=300:duration=0.4", "track." + ext)
pillow_heif.from_bytes("RGB", (64, 64), bytes([10, 20, 30]) * 4096).save(str(root / "photo.heic"))
(root / "note.txt").write_text("A tiny note", encoding="utf-8")
note = docx.Document()
note.add_paragraph("Hello")
note.save(str(root / "note.docx"))
with pymupdf.open() as pdf:
    pdf.new_page()
    pdf.save(root / "note.pdf")

if "--large" in sys.argv[2:]:
    from PIL import Image
    photos = root / "print"
    photos.mkdir()
    for i in range(12):
        size = (4608, 3456) if i == 0 else (3000, 2000)
        noise = Image.effect_noise(size, 65 if i == 0 else 14)
        noise.convert("RGB").save(photos / f"{i:02}.jpg", quality=95 if i == 0 else 80)
