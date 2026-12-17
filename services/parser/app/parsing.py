import threading
from io import BytesIO

import pypdfium2 as pdfium
from docling.datamodel.base_models import DocumentStream, InputFormat
from docling.datamodel.pipeline_options import PdfPipelineOptions
from docling.document_converter import DocumentConverter, PdfFormatOption
from docling_core.types.doc import DocItemLabel, DoclingDocument, TableItem

from app.models import BBox, Element, Page, ParseResult

# 03-ingestion-pipeline.md $4.1
MAX_PAGES = 300

HEADING_LABELS = {DocItemLabel.TITLE, DocItemLabel.SECTION_HEADER}
PARAGRAPH_LABELS = {
    DocItemLabel.TEXT,
    DocItemLabel.PARAGRAPH,
    DocItemLabel.CAPTION,
    DocItemLabel.FOOTNOTE,
}

# page headers/footer (running titles, page numbers) and pictures are skipped: noise for search


class UnreadablePdferror(Exception):
    """Corrupt, encrypted or not a PDF at all. Retrying will not help."""

class TooManyPageserror(Exception):
    def __init__(self, page_count: int) -> None:
        super().__init__(f"The PDF hase {page_count} pages; the limit is {MAX_PAGES}.")
        self.page_count = page_count

class PdfParser:
    """Wraps Docling. Create once: loading the layout models takes seconds."""

    def __init__(self) -> None:
        options = PdfPipelineOptions(
            do_ocr=False, # text Pdfs only for now; OCR is slow (03 $4.1)
            do_table_structure=True, # rows/columns, so tables become markdown
        )

        self._converter = DocumentConverter(
            format_options={InputFormat.PDF: PdfFormatOption(pipeline_options=options)}
        )

        self._lock = threading.Lock()

    def warm_up(self) -> None:
        """Load the model now, so the first real request is not slow."""
        self._converter.initialize_pipeline(InputFormat.PDF)

    def parse(self, data: bytes, file_name: str = "document.pdf") -> ParseResult:
        page_count = count_pages(data)
        if page_count > MAX_PAGES:
            raise TooManyPageserror(page_count)

        # one conversation at a time: the models are shared and use all CPU cores anyway
        with self._lock:
            result = self._converter.convert(DocumentStream(name=file_name, stream=BytesIO(data)))

        return to_parse_result(result.document)


def count_pages(data: bytes) -> int:
    """Opening the file with pdfium is a cheap check that it is a real, unencrypted PDF."""
    try:
        pdf = pdfium.PdfDocument(data)
    except pdfium.PdfiumError as error:
        raise UnreadablePdferror(str(error)) from error
    try:
        return len(pdf)
    finally:
        pdf.close()


def to_parse_result(doc: DoclingDocument) -> ParseResult:
    pages = [
        Page(page=number, width=round(page.size.width, 2), height=round(page.size.height, 2))
        for number, page in sorted(doc.pages.items())
    ]

    page_heights = {page.page: page.height for page in pages}

    elements: list[Element] = []
    for item, depth in doc.iterate_items():
        label = getattr(item, "label", None)
        prov = getattr(item, "prov", None)
        if not prov:
            continue
        first = prov[0]
        bbox = to_top_left(first.bbox, page_heights[first.page_no])

        if label in HEADING_LABELS:
            level = 1 if label == DocItemLabel.TITLE else 1 + getattr(item, "level", 1)
            elements.append(Element(type="heading", page=first.page_no, bbox=bbox, text=item.text, level=level))
        elif label in PARAGRAPH_LABELS:
            elements.append(Element(type="paragraph", page=first.page_no, bbox=bbox, text=item.text))
        elif label == DocItemLabel.LIST_ITEM:
            elements.append(Element(type="list_item", page=first.page_no, bbox=bbox, text=item.text))
        elif isinstance(item, TableItem):
            markdown = item.export_to_markdown(doc=doc)
            elements.append(Element(type="table", page=first.page_no, bbox=bbox, text=markdown))

    # Drop empty text (e.g. a heading that was only an image)
    elements = [e for e in elements if e.text.strip()]
    return ParseResult(page_count=len(pages), pages=pages, elements=elements)


def to_top_left(bbox, page_height: float) -> BBox:
    """PDF coordinates start bottom-left; the viewer start top-left. Convert once, here."""
    box = bbox.to_top_left_origin(page_height=page_height)
    return BBox(
        x=round(box.l, 2),
        y=round(box.t, 2),
        w=round(box.r - box.l, 2),
        h=round(box.b - box.t, 2)
    )