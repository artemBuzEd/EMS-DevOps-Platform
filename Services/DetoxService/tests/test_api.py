import asyncio
import json
import logging
import threading
import time

import pytest
from fastapi.testclient import TestClient

from app.main import Settings, create_app

from .fakes import FakeBroker, StubScorer


def wait_for(condition, timeout=5.0):
    deadline = time.monotonic() + timeout
    while not condition():
        assert time.monotonic() < deadline, "condition not met in time"
        time.sleep(0.01)


class Harness:
    def __init__(self, model_dir, scorer=None, connect_failures=0):
        self.settings = Settings(model_dir=str(model_dir), model_version="stub-v1", rabbitmq_url="amqp://fake/")
        self.scorer = scorer or StubScorer()
        self.broker = FakeBroker()
        self.model_gate = threading.Event()
        self.broker_gate = threading.Event()
        self.connect_failures = connect_failures
        self.app = create_app(self.settings, load_model=self.load_model, connect=self.connect, retry_delay=0.01)

    def load_model(self, settings):
        assert self.model_gate.wait(5)
        return self.scorer

    async def connect(self, url):
        while not self.broker_gate.is_set():
            await asyncio.sleep(0.01)
        if self.connect_failures:
            self.connect_failures -= 1
            raise ConnectionError("broker not up yet")
        return await self.broker.connect(url)

    def open(self):
        self.model_gate.set()
        self.broker_gate.set()


def test_health_is_503_until_the_model_and_the_broker_are_ready(tmp_path):
    harness = Harness(tmp_path)
    with TestClient(harness.app) as client:
        assert client.get("/alive").status_code == 200
        assert client.get("/health").status_code == 503
        assert client.post("/v1/predict", json={"text": "hi"}).status_code == 503
        assert client.get("/v1/model").status_code == 503

        harness.model_gate.set()
        wait_for(lambda: client.get("/v1/model").status_code == 200)
        assert harness.scorer.texts, "warm up prediction has to run before the model counts as ready"
        assert client.get("/health").status_code == 503

        harness.broker_gate.set()
        wait_for(lambda: client.get("/health").status_code == 200)

        harness.broker.connections[0].connected.clear()
        assert client.get("/health").status_code == 503
        assert client.get("/alive").status_code == 200


def test_health_is_503_while_the_broker_is_connected_but_the_model_is_not_loaded(tmp_path):
    harness = Harness(tmp_path)
    harness.broker_gate.set()
    with TestClient(harness.app) as client:
        time.sleep(0.1)
        assert client.get("/health").status_code == 503
        harness.model_gate.set()
        wait_for(lambda: client.get("/health").status_code == 200)


def test_health_stays_503_when_the_warm_up_prediction_fails(tmp_path):
    harness = Harness(tmp_path, scorer=StubScorer(error=RuntimeError("broken weights")))
    harness.open()
    with TestClient(harness.app) as client:
        wait_for(lambda: harness.scorer.texts)
        time.sleep(0.1)
        assert client.get("/health").status_code == 503
        assert harness.broker.connections == []


def test_keeps_retrying_until_the_broker_accepts_the_connection(tmp_path):
    harness = Harness(tmp_path, connect_failures=2)
    harness.open()
    with TestClient(harness.app) as client:
        wait_for(lambda: client.get("/health").status_code == 200)


def test_shutdown_stops_consuming_and_closes_the_connection(tmp_path):
    harness = Harness(tmp_path)
    harness.open()
    with TestClient(harness.app) as client:
        wait_for(lambda: client.get("/health").status_code == 200)

    assert harness.broker.queues["moderation.requests"].callback is None
    assert harness.broker.channels[0].is_closed
    assert harness.broker.connections[0].is_closed


def test_predict_returns_the_same_scores_as_a_result_message(tmp_path):
    harness = Harness(tmp_path)
    harness.open()
    with TestClient(harness.app) as client:
        wait_for(lambda: client.get("/health").status_code == 200)

        response = client.post("/v1/predict", json={"text": "you are awful"})

    assert response.status_code == 200
    assert response.json() == {
        "probabilities": {"hate": 0.0331, "offensive": 0.662, "neither": 0.3049},
        "harmful": 0.6951,
        "label": "offensive",
        "windows": 1,
        "model_version": "stub-v1",
    }
    assert harness.scorer.texts[-1] == "you are awful"


@pytest.mark.parametrize("body", [{}, {"text": 5}, {"text": None}])
def test_predict_rejects_a_body_without_text(tmp_path, body):
    harness = Harness(tmp_path)
    harness.open()
    with TestClient(harness.app) as client:
        wait_for(lambda: client.get("/health").status_code == 200)

        assert client.post("/v1/predict", json=body).status_code == 422


def test_model_endpoint_reports_the_model_and_both_sets_of_versions(tmp_path, caplog):
    (tmp_path / "environment.json").write_text(json.dumps(
        {"python": "3.12.16", "torch": "0.0.1+cu132", "service_pin": "ignored"}))
    harness = Harness(tmp_path)
    harness.open()
    with caplog.at_level(logging.WARNING), TestClient(harness.app) as client:
        wait_for(lambda: client.get("/health").status_code == 200)
        body = client.get("/v1/model").json()

    versions = body.pop("versions")
    assert body == {
        "model_version": "stub-v1",
        "base_model": "stub-base",
        "labels": ["hate", "offensive", "neither"],
        "max_len": 128,
        "logit_bias": [-1.0, 0.5, 0.0],
    }
    assert set(versions["installed"]) == {"python", "torch", "transformers", "tokenizers", "numpy"}
    assert versions["expected"] == {"python": "3.12.16", "torch": "0.0.1+cu132"}
    warnings = [r.getMessage() for r in caplog.records if r.levelno == logging.WARNING]
    assert any("torch" in w and "0.0.1+cu132" in w for w in warnings)
