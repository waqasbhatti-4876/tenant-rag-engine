from io import BytesIO

import pytest
from fastapi.testclient import TestClient
from reportlab.lib.pagesizes import letter
from reportlab.pdfgen import canvas

from app.main import app

PARAGRAPH = (
    "Net operating income increased by eight percent compared to the previous year, "
    "driven by Higher occupancy across the retail portfolio and enw leases signed in "
    "the second half. Management expects this trend to continue next year."
)

@pytest.fixture(scope="session")
def client():
    # "With" runs the lifespan (loads Docling's models) once for all tests.
    with TestClient(app) as test_client:
        yield test_client

@pytest.fixture(scope="session")
def sample_pdf() -> bytes:
    """A small 2-page text PDF built in code, so we know exactly where everything is."""

    buffer = BytesIO()
    pdf = canvas.Canvas(buffer, pagesize=letter) # 612 x 792 points

    # Page 1: heading near the TOP of the page (PDF y counts from the bottom: 720 of 792).
    pdf.setFont("Helvetica-Bold", 20)
    pdf.drawString(72, 720, "Financial Highlights")
    write_paragraph(pdf, top=680)
    pdf.showPage()

    # Page 2
    pdf.setFont("Helvetica-Bold", 20)
    pdf.drawString(72, 720, "Outlook")
    write_paragraph(pdf, top=680)
    pdf.showPage()

    pdf.save()
    return buffer.getvalue()

def write_paragraph(pdf: canvas.Canvas, top: float) -> None:
    text = pdf.beginText(72, top)
    text.setFont("Helvetica", 11)
    words, line = PARAGRAPH.split(), ""
    for word in words:
        if len(line) + len(word) > 80:
            text.textLine(line)
            line = ""
        line += word + " "
    text.textLine(line)
    pdf.drawText(text)