# syntax=docker/dockerfile:1

FROM python:3.12-slim

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    PIP_NO_CACHE_DIR=1 \
    HF_HOME=/models

WORKDIR /app

# 1. Dependencies (cached until requirements.txt changes)

COPY requirements.txt .
RUN pip install -r requirements.txt

# 2. Docling's models, downloaded at buid time so the container never needs the internet
RUN python - << 'PY'
from docling.datamodel.base_models import InputFormat
from docling.datamodel.pipeline_options import PdfPipelineOptions
from docling.document_converter import DocumentConverter, PdfFormatOption
options = PdfPipelineOptions(do_ocr=False, do_table_structure=True)
DocumentConverter(format_options={InputFormat.PDF: PdfFormatOption(pipeline_options=options)}).initialize_pipeline(InputFormat.PDF)
PY

# 3. The reranker model (ADR-003), also downloaded at build time.
#    Another model: docker compose build --build-arg RERANK_MODEL=cross-encoder/ms-marco-MiniLM-L-6-v2
ARG RERANK_MODEL=cross-encoder/ms-marco-MiniLM-L-4-v2
ENV RERANK_MODEL=${RERANK_MODEL}
RUN python -c "import os; from transformers import AutoModelForSequenceClassification as M, AutoTokenizer as T; n = os.environ['RERANK_MODEL']; T.from_pretrained(n); M.from_pretrained(n)"
ENV HF_HUB_OFFLINE=1

# 4. Our code (changes most often, so it come last)
COPY app ./app

# Run as a normal user, not root
RUN useradd --create-home --uid 10001 parser
USER parser

EXPOSE 8000
HEALTHCHECK --interval=10s --timeout=3s --start-period=60s --retries=5 \
    CMD python -c "import urllib.request; urllib.request.urlopen('http://localhost:8000/health')"
CMD ["uvicorn", "app.main:app", "--host", "0.0.0.0", "--port", "8000"]