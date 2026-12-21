import os

import torch
from transformers import AutoModelForSequenceClassification, AutoTokenizer

# ADR-003, chosen by measurement on 30 real chunks, 4 CPUs: L-4 ~0.55 s, L-6 ~0.9 s, bge-reranker-v2-m3 ~60 s.
# The golden-set A/B (Week 4) can switch to L-6 with RERANK_MODEL.
DEFAULT_MODEL = "cross-encoder/ms-marco-MiniLM-L-4-v2"

# The model reads at most 512 tokens of "question + passage". Longer passages are cut at the end.
MAX_TOKENS = 512

# Every batch is padded to its longest passage. Sorting by length and using small batches keeps
# short passages from being padded to the longest one: about 2x faster on real chunks.
BATCH_SIZE = 8

class Reranker:
    """
    A cross-encoder: reads the question and one passage TOGETHER and scores how well the
        passage asnwers it. Slower than comparing embeddings, but much more precise, so it is only used on the ~30 candidates that hybrid search already found.
    """

    def __init__(self, model_name: str | None = None) -> None:
        self.model_name = model_name or os.environ.get("RERANK_MODEL", DEFAULT_MODEL)
        self._tokenizer = AutoTokenizer.from_pretrained(self.model_name)
        self._model = AutoModelForSequenceClassification.from_pretrained(self.model_name).eval()

    def score(self, query: str, passages: list[str]) -> list[float]:
        """One score per passage, same order, between 0 (unrelated) and 1 (answers the question)."""
        scores = [0.0] * len(passages)
        by_length = sorted(range(len(passages)), key=lambda i: len(passages[i]))

        with torch.inference_mode():
            for start in range(0, len(by_length), BATCH_SIZE):
                batch = by_length[start : start +BATCH_SIZE]
                inputs = self._tokenizer(
                    [query] * len(batch),
                    [passages[i] for i in batch],
                    padding=True,
                    truncation="only_second", # never cut the question, only the passage
                    max_length=MAX_TOKENS,
                    return_tensors="pt"
                )
                logits = self._model(**inputs).logits.squeeze(-1)
                for index, value in zip(batch, torch.sigmoid(logits).tolist()):
                    scores[index] = value #back to the callers's orders

        return scores