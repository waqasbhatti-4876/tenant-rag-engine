import app.parsing

def parse(client, content: bytes, name: str = "sample.pdf"):
    return client.post("/parse", files={"file": (name, content, "application/pdf")})


def test_health(client):
    response = client.get("health")

    assert response.status_code == 200
    assert response.json() == {"status": "ok"}


def test_parse_returns_pages_and_elements(client, sample_pdf):
    response = parse(client, sample_pdf)

    assert response.status_code == 200
    body = response.json()
    assert body["pageCount"] == 2
    assert body["pages"][0] == {"page": 1, "width": 612.0, "height": 792.0}
    texts = [e["text"] for e in body["elements"]]
    assert "Financial Highlights" in texts
    assert any(t.startswith("Net operating income") for t in texts)


def test_headings_are_detected_with_their_page(client, sample_pdf):
    elements = parse(client, sample_pdf).json()["elements"]

    headings = {e["text"]: e for e in elements if e["type"] == "heading"}
    assert headings["Financial Highlights"]["page"] == 1
    assert headings["Outlook"]["page"] == 2


def test_bounding_boxes_use_a_top_left_origin(client, sample_pdf):
    elements = parse(client, sample_pdf).json()["elements"]

    heading = next(e for e in elements if e["text"] == "Financial Highlights")
    paragraph = next(e for e in elements if e["text"].startswith("Net operating income") and e["page"]  == 1)

    # Drawn 72pt from the left, near the top. With a bottom-left origin y would be ~720
    assert abs(heading["bbox"]["x"] - 72) < 5
    assert heading["bbox"]["y"] < 100
    # Further down the page means a larger y.
    assert paragraph["bbox"]["y"] > heading["bbox"]["y"]
    assert heading["bbox"]["w"] > 0 and heading["bbox"]["h"] > 0


def test_a_file_that_is_not_a_pdf_returns_422(client):
    response = parse(client, b"MZ this is really an exe", name="invoice.pdf")

    assert response.status_code == 422
    assert response.json()["code"] == "unreadable_pdf"


def test_too_many_pages_returns_422(client, sample_pdf, monkeypatch):
    monkeypatch.setattr(app.parsing, "MAX_PAGES", 1)

    response = parse(client, sample_pdf)

    assert response.status_code == 422
    assert response.json()["code"] == "too_many_pages"