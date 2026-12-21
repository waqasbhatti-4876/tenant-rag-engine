import logging
import time
from contextlib import asynccontextmanager

from fastapi import FastAPI, UploadFile
from fastapi.responses import JSONResponse

from app.models import ParseResult, RerankRequest, RerankResult
from app.parsing import PdfParser, TooManyPageserror, UnreadablePdferror
from app.reranking import Reranker

# same limit as the .NET upload endpoint
MAX_SIZE_BYTES = 50 * 1024 * 1024

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s: %(message)s")
logger = logging.getLogger("parser")

@asynccontextmanager
async def lifespan(app: FastAPI):
    # Load Docling's models once at startup, not on the first request.
    parser = PdfParser()
    parser.warm_up()
    app.state.parser = parser
    app.state.reranker = Reranker()
    logger.info("Parser ready (reranker: %s)", app.state.reranker.model_name)
    yield

app = FastAPI(title="TenantRag Parser", lifespan=lifespan)


def problem(status: int, title: str, code: str, detail: str) -> JSONResponse:
    """RFC 9457 Problem Details, the sam shape as the .NET Api's errors.""" 

    return JSONResponse(
        status_code=status,
        content={"title": title, "status": status, "detail": detail, "code": code},
        media_type="application/problem+json"
    )

@app.get("/health")
def health() -> dict[str, str]:
    # Only asnswers after lifespan finsihed, i.e once the models are loaded.
    return {"status": "ok"}

# A plain "def" (not "async def"): Docling is slow, CPU-bound code, so FastAPI runs it
# in a worker thread and the server stays responsive (e.g. /health) while parsing

@app.post("/parse", response_model=ParseResult, response_model_exclude_none=True)
def parse(file: UploadFile):
    data = file.file.read(MAX_SIZE_BYTES + 1)
    if len(data) > MAX_SIZE_BYTES:
        return problem(413, "File too large", "file_too_large", "The maximum size is 50MB.")

    started = time.perf_counter()
    try:
        result = app.state.parser.parse(data, file.filename or "document.pdf")
    except UnreadablePdferror:
        return problem(422, "Could not read PDF", "unreadable_pdf", "The file is corrupt, encrypted or not a PDF.")
    except TooManyPageserror as error:
        return problem(422, "Too many pages", "too_many_pages", str(error))

    logger.info(
        "Parsed %d pages into %d elements in %.1fs",
        result.page_count,
        len(result.elements),
        time.perf_counter() - started
    )

    return result

# Also a plain "def": the model runs on the CPU. It is not behind the parse lock, so a question
# never waits for a long PDF to finish (they only share the CPU cores).
@app.post("/rerank", response_model=RerankResult)
def rerank(request: RerankRequest):
    started = time.perf_counter()
    scores = app.state.reranker.score(request.query, request.passages)

    # Counts and timing only: the query and passages are tenant data and never logged (ADR-003).
    logger.info(
        "Reranked %d passages in %.0f ms",
        len(request.passages),
        (time.perf_counter() - started) * 1000
    )
    return RerankResult(scores=scores)