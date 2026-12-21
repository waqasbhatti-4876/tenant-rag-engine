import logging

QUESTION = "How much did net operating income grow?"
ANSWER = "Net operating income increased by eight percent compared to the previous year."
NEAR_MISS = "Operating expenses were flat, and the company paid a quarterly dividend."
UNRELATED = "The board met four times and approved the new travel policy."


def rerank(client, query, passages):
    return client.post("/rerank", json={"query": query, "passages": passages})


def test_scores_the_passage_that_answers_the_question_highest(client):
    response = rerank(client, QUESTION, [UNRELATED, ANSWER, NEAR_MISS])

    assert response.status_code == 200
    scores = response.json()["scores"]
    assert len(scores) == 3  # one per passage, same order
    assert scores[1] == max(scores)
    assert scores[1] > 0.5 > scores[0]


def test_scores_come_back_in_the_callers_order_across_batches(client):
    # Passages are scored in length-sorted batches of 8; the answer must still be at index 9.
    passages = [UNRELATED] * 5 + [NEAR_MISS * 3] * 4 + [ANSWER] + [UNRELATED + " " + NEAR_MISS] * 6

    scores = rerank(client, QUESTION, passages).json()["scores"]

    assert len(scores) == 16
    assert scores.index(max(scores)) == 9


def test_scores_are_between_0_and_1(client):
    scores = rerank(client, QUESTION, [ANSWER, UNRELATED]).json()["scores"]

    assert all(0 <= s <= 1 for s in scores)


def test_a_passage_longer_than_the_model_can_read_is_cut_not_rejected(client):
    long_passage = ANSWER + " More text." * 2_000  # far over 512 tokens

    response = rerank(client, QUESTION, [long_passage[:20_000]])

    assert response.status_code == 200


def test_never_logs_the_question_or_the_passages(client, caplog):
    with caplog.at_level(logging.INFO):
        rerank(client, "secret-question-text", ["secret-passage-text"])

    assert "Reranked 1 passages" in caplog.text
    assert "secret" not in caplog.text


def test_rejects_an_empty_list_of_passages(client):
    assert rerank(client, QUESTION, []).status_code == 422


def test_rejects_too_many_passages(client):
    assert rerank(client, QUESTION, [ANSWER] * 65).status_code == 422


def test_rejects_an_empty_question(client):
    assert rerank(client, "", [ANSWER]).status_code == 422