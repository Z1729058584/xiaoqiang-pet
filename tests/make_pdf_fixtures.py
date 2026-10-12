"""Create disposable encryption fixtures, not user document deliverables."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path("work/pdf-test-libs").resolve()))
from pypdf import PdfWriter

target = Path("tests/fixtures")
target.mkdir(exist_ok=True)
for filename, password in [("encrypted.pdf", "fixture-secret"), ("owner-encrypted.pdf", "")]:
    writer = PdfWriter()
    writer.add_blank_page(width=600, height=800)
    writer.encrypt(password, owner_password="fixture-owner", algorithm="RC4-128")
    writer.write(target / filename)
