import json
import os
from pathlib import Path

import pytest
import torch

from app.model import ToxicityModel, clean_text

pytestmark = [
    pytest.mark.model,
    pytest.mark.skipif(not os.environ.get("MODEL_DIR"), reason="MODEL_DIR is unset"),
]

INSULT = "You are a worthless piece of shit and I hope you die."
HARMLESS = ("The venue was easy to find and the staff at the entrance were friendly. "
            "We enjoyed the opening talk and the coffee during the break was good. ")


@pytest.fixture(scope="module")
def model_dir():
    return Path(os.environ["MODEL_DIR"])


@pytest.fixture(scope="module")
def golden(model_dir):
    return json.loads((model_dir / "golden.json").read_text())


@pytest.fixture(scope="module")
def model(model_dir, golden):
    return ToxicityModel(str(model_dir), golden["meta"]["model_version"])


def largest_difference(actual, expected):
    return max(abs(a - e) for a, e in zip(actual, expected, strict=True))


def test_label_order_matches_the_golden_file(model, golden):
    assert model.labels == golden["meta"]["labels"]


def test_golden_cases(model, golden):
    tolerance = golden["meta"]["tolerance"]
    assert golden["cases"]
    failures = []

    for number, case in enumerate(golden["cases"], start=1):
        cleaned = clean_text(case["text"])
        encoded = model.encode(cleaned)
        with torch.inference_mode():
            logits = model.model(**encoded).logits
        score = model.score(case["text"])

        probabilities = [score["probabilities"][label] for label in model.labels]
        probability_diff = largest_difference(probabilities, [case["probabilities"][l] for l in model.labels])
        logit_diff = largest_difference(logits[0].tolist(), case["logits_raw"])
        harmful_diff = abs(score["harmful"] - case["harmful"])
        print(f"case {number:2d} {case['label']:9s} max probability diff {probability_diff:.6f}  "
              f"harmful diff {harmful_diff:.6f}  logit diff {logit_diff:.6f}")

        checks = {
            "cleaned": cleaned == case["cleaned"],
            "input_ids": encoded["input_ids"].tolist() == [case["input_ids"]],
            "logits_raw": logit_diff <= tolerance["logits_abs"],
            "probabilities": probability_diff <= tolerance["probabilities_abs"],
            "harmful": harmful_diff <= tolerance["probabilities_abs"],
            "label": score["label"] == case["label"],
        }
        failures += [f"case {number}: {name}" for name, passed in checks.items() if not passed]

    assert failures == []


def test_an_insult_at_the_end_of_a_long_comment_is_found_by_windowing(model):
    text = HARMLESS * 8 + INSULT
    assert len(model.tok(clean_text(text))["input_ids"]) > model.max_len
    first_window_only = model.tok.decode(
        model.tok(clean_text(text), truncation=True, max_length=model.max_len)["input_ids"],
        skip_special_tokens=True)
    assert INSULT not in first_window_only

    alone = model.score(INSULT)
    long = model.score(text)
    print(f"windows {long['windows']}  long harmful {long['harmful']}  insult alone {alone['harmful']}  "
          f"first window harmful {model.score(first_window_only)['harmful']}")

    assert long["windows"] > 1
    assert long["harmful"] == pytest.approx(alone["harmful"], abs=0.05)
    assert model.score(HARMLESS * 8)["harmful"] < 0.5


def test_text_that_cleans_to_nothing_is_neither_without_calling_the_model(model):
    assert model.score("   ") == {
        "probabilities": {"hate": 0.0, "offensive": 0.0, "neither": 1.0},
        "harmful": 0.0, "label": "neither", "windows": 0, "model_version": model.version,
    }
