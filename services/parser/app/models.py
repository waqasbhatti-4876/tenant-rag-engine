from typing import Literal, Annotated

from pydantic import BaseModel, ConfigDict, Field
from pydantic.alias_generators import to_camel


class ApiModel(BaseModel):
    """JSON in camelCase (pageCount), like the .NET Api."""
    model_config = ConfigDict(alias_generator=to_camel, populate_by_name=True)


class BBox(ApiModel):
    """Top-left origin, in PDF points (1/72 inch), same as the PDF viewer."""

    x: float
    y: float
    w: float
    h: float


class Page(ApiModel):
    page: int
    width: float
    height: float

ElementType = Literal["heading", "paragraph", "list_item", "table"]


class Element(ApiModel):
    type: ElementType
    page: int
    bbox: BBox
    text: str # tables: the table as markdown
    level: int | None = None # headings only: 1 = document title, 2+ = sections


class ParseResult(ApiModel):
    page_count: int
    pages: list[Page]
    elements: list[Element]

class RerankRequest(ApiModel):
    query: str = Field(min_length=1, max_length=2_000)
    # Hybrid search sends 30; the cap keeps one request from tying up the CPU.
    passages: list[Annotated[str, Field(max_length=20_000)]] = Field(min_length=1, max_length=64)

class RerankResult(ApiModel):
    scores: list[float] #same order as the passage