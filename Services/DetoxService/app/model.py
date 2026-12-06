import html
import json
import os
import platform
import re
from importlib import metadata
from typing import Protocol

# must be set before transformers is imported
os.environ.setdefault("HF_HUB_OFFLINE", "1")

import torch
from transformers import AutoModelForSequenceClassification, AutoTokenizer

PINNED_PACKAGES = ("torch", "transformers", "tokenizers", "numpy")


class Scorer(Protocol):
    version: str
    base_model: str
    labels: list[str]
    max_len: int
    logit_bias: list[float]

    def score(self, text: str) -> dict: ...


def clean_text(text: str) -> str:
    text = html.unescape(str(text))
    text = re.sub(r"https?://\S+|www\.\S+", "http", text)
    text = re.sub(r"<user>|@\w+", "@user", text)
    text = re.sub(r"<(number|percent|date|time|money)>", "0", text)
    text = re.sub(r"<[a-z]+>", "", text)
    text = re.sub(r"\bRT\b\s*:?", "", text)
    text = re.sub(r"(@user\s*:?\s*){2,}", "@user ", text)
    return re.sub(r"\s+", " ", text).strip()


class ToxicityModel:
    def __init__(self, model_dir: str, version: str):
        self.version = version
        self.tok = AutoTokenizer.from_pretrained(model_dir)
        self.model = AutoModelForSequenceClassification.from_pretrained(model_dir).eval()
        with open(os.path.join(model_dir, "inference_config.json")) as f:
            cfg = json.load(f)
        self.logit_bias = cfg["logit_bias"]
        self.bias = torch.tensor(self.logit_bias)
        self.temperature = cfg.get("temperature", 1.0)
        self.max_len = cfg["max_len"]
        self.base_model = cfg["base_model"]
        self.labels = [self.model.config.id2label[i] for i in range(3)]  # hate, offensive, neither

    def encode(self, cleaned: str):
        enc = self.tok(cleaned, truncation=True, max_length=self.max_len, stride=32,
                       return_overflowing_tokens=True, padding=True, return_tensors="pt")
        enc.pop("overflow_to_sample_mapping", None)
        return enc

    @torch.inference_mode()
    def score(self, text: str) -> dict:
        cleaned = clean_text(text)
        if not cleaned:
            return {"probabilities": {"hate": 0.0, "offensive": 0.0, "neither": 1.0},
                    "harmful": 0.0, "label": "neither", "windows": 0, "model_version": self.version}
        logits = self.model(**self.encode(cleaned)).logits      # one row per window
        probs = torch.softmax((logits + self.bias) / self.temperature, dim=-1)
        p = probs[probs[:, 2].argmin()].tolist()                # worst window
        return {
            "probabilities": {l: round(v, 4) for l, v in zip(self.labels, p)},
            "harmful": round(1 - p[2], 4),
            "label": self.labels[max(range(3), key=lambda i: p[i])],
            "windows": int(probs.shape[0]),
            "model_version": self.version,
        }


def installed_versions() -> dict[str, str]:
    return {"python": platform.python_version()} | {name: metadata.version(name) for name in PINNED_PACKAGES}


def expected_versions(model_dir: str) -> dict[str, str]:
    path = os.path.join(model_dir, "environment.json")
    if not os.path.isfile(path):
        return {}
    with open(path) as f:
        environment = json.load(f)
    return {name: environment[name] for name in ("python", *PINNED_PACKAGES) if name in environment}
