import asyncio
import logging
import threading
from concurrent.futures import ThreadPoolExecutor

import aio_pika
import pytest

from app.consumer import ModerationConsumer

from .fakes import FakeBroker, StubScorer, a_request

pytestmark = pytest.mark.anyio


@pytest.fixture
def broker():
    return FakeBroker()


@pytest.fixture
def executor():
    with ThreadPoolExecutor(max_workers=1) as pool:
        yield pool


@pytest.fixture
def start(broker, executor):
    async def _start(scorer=None, **options):
        scorer = scorer or StubScorer()
        consumer = ModerationConsumer(
            scorer, executor, await broker.connect(), prefetch_count=16, redelivery_delay=0, **options)
        await consumer.start()
        return consumer

    return _start


def results(broker):
    return broker.queues["moderation.results"].bodies()


def dead_letters(broker):
    return [m.body for m in broker.queues["moderation.requests.dlq"].messages]


async def test_declares_the_moderation_topology(broker, start):
    await start()

    exchange = broker.exchanges["moderation"]
    assert (exchange.type, exchange.durable) == (aio_pika.ExchangeType.DIRECT, True)
    assert broker.queues["moderation.requests"].arguments == {
        "x-queue-type": "quorum",
        "x-delivery-limit": 5,
        "x-dead-letter-exchange": "",
        "x-dead-letter-routing-key": "moderation.requests.dlq",
    }
    assert broker.queues["moderation.results"].arguments == {"x-queue-type": "quorum"}
    assert all(queue.durable for queue in broker.queues.values())
    assert broker.bindings == {
        ("moderation", "request"): "moderation.requests",
        ("moderation", "result"): "moderation.results",
    }
    channel = broker.channels[0]
    assert (channel.publisher_confirms, channel.on_return_raises, channel.prefetch_count) == (True, True, 16)


async def test_scores_a_request_and_publishes_the_result(broker, start):
    scorer = StubScorer()
    await start(scorer)

    request = broker.send_request(a_request())
    await broker.settle()

    assert scorer.texts == ["raw comment text"]
    [result] = results(broker)
    assert result.pop("message_id") != a_request()["message_id"]
    assert result.pop("scored_at").endswith("Z")
    assert result.pop("processing_ms") >= 0
    assert result == {
        "schema": 1,
        "moderation_attempt_id": "5b8f6a1c-9a53-4d5a-8f2a-1c2d3e4f5a6b",
        "comment_id": 1234,
        "comment_version": 3,
        "outcome": "scored",
        "probabilities": {"hate": 0.0331, "offensive": 0.662, "neither": 0.3049},
        "harmful": 0.6951,
        "label": "offensive",
        "windows": 1,
        "model_version": "stub-v1",
        "error": None,
        "correlation_id": "c0ffee00-0000-4000-8000-000000000001",
    }
    [published] = broker.queues["moderation.results"].messages
    assert published.correlation_id == "c0ffee00-0000-4000-8000-000000000001"
    assert published.content_type == "application/json"
    assert published.delivery_mode == aio_pika.DeliveryMode.PERSISTENT
    assert request.state == "acked"


async def test_acks_only_after_the_result_is_confirmed(broker, start):
    await start()
    broker.confirms.clear()

    request = broker.send_request(a_request())
    await asyncio.wait_for(broker.publish_started.wait(), 5)
    await asyncio.sleep(0.05)
    assert request.state == "unacked"

    broker.confirms.set()
    await broker.settle()
    assert broker.events == ["publish started", "confirmed", "acked"]


async def test_a_failed_publish_redelivers_the_request(broker, start):
    await start()
    broker.publish_failures = 1

    request = broker.send_request(a_request())
    await broker.settle()

    assert request.state == "acked"
    assert len(results(broker)) == 1
    assert dead_letters(broker) == []


async def test_repeated_publish_failures_end_in_the_dead_letter_queue(broker, start):
    await start()
    broker.publish_failures = 100

    request = broker.send_request(a_request())
    await broker.settle()

    assert request.state == "rejected"
    assert dead_letters(broker) == [request.body]
    assert results(broker) == []


@pytest.mark.parametrize(
    "body",
    [
        b"not json",
        b"\xff\xfe",
        b"[]",
        b'{"schema": 1}',
        a_request(schema=2),
        a_request(comment_id="1234"),
        # too long to be copied into the amqp correlation_id property
        a_request(correlation_id="é" * 128),
    ],
)
async def test_bad_input_goes_to_the_dead_letter_queue(broker, start, body):
    scorer = StubScorer()
    await start(scorer)

    request = broker.send_request(body)
    await broker.settle()

    assert dead_letters(broker) == [request.body]
    assert results(broker) == []
    assert scorer.texts == []


async def test_a_model_error_publishes_a_failed_outcome_and_acks(broker, start):
    await start(StubScorer(error=RuntimeError("tensor shape mismatch")))

    request = broker.send_request(a_request())
    await broker.settle()

    [result] = results(broker)
    assert result["outcome"] == "failed"
    assert result["error"] == "RuntimeError: tensor shape mismatch"
    assert [result[k] for k in ("probabilities", "harmful", "label", "windows")] == [None] * 4
    assert result["model_version"] == "stub-v1"
    assert result["moderation_attempt_id"] == "5b8f6a1c-9a53-4d5a-8f2a-1c2d3e4f5a6b"
    assert request.state == "acked"
    assert dead_letters(broker) == []


async def test_a_duplicate_redelivery_produces_another_result_for_the_same_attempt(broker, start):
    await start()

    broker.send_request(a_request())
    broker.send_request(a_request())
    await broker.settle()

    first, second = results(broker)
    assert first["moderation_attempt_id"] == second["moderation_attempt_id"] == a_request()["moderation_attempt_id"]
    assert first["message_id"] != second["message_id"]


async def test_inference_runs_off_the_event_loop(broker, start):
    scorer = StubScorer()
    await start(scorer)

    broker.send_request(a_request())
    await broker.settle()

    assert scorer.threads and threading.get_ident() not in scorer.threads


@pytest.mark.parametrize("error", [None, RuntimeError("boom")])
async def test_comment_text_is_not_logged_at_info_or_above(broker, start, caplog, error):
    caplog.set_level(logging.INFO)
    await start(StubScorer(error=error))

    broker.send_request(a_request(text="zebra-secret"))
    broker.send_request(a_request(text="zebra-secret", schema=2))
    await broker.settle()

    assert "c0ffee00-0000-4000-8000-000000000001" in caplog.text
    assert "zebra-secret" not in caplog.text


async def test_stop_finishes_in_flight_messages_before_closing_the_channel(broker, start):
    consumer = await start()
    broker.confirms.clear()
    request = broker.send_request(a_request())
    await asyncio.wait_for(broker.publish_started.wait(), 5)

    stopping = asyncio.create_task(consumer.stop())
    await asyncio.sleep(0.05)
    assert not stopping.done()
    assert broker.queues["moderation.requests"].callback is None

    broker.confirms.set()
    await asyncio.wait_for(stopping, 5)
    assert request.state == "acked"
    assert broker.channels[0].is_closed


async def test_stop_does_not_wait_for_a_broker_that_is_down(broker, start):
    consumer = await start()
    broker.connections[0].connected.clear()

    await asyncio.wait_for(consumer.stop(), 1)


async def test_stop_gives_up_on_a_result_that_is_never_confirmed(broker, start):
    consumer = await start(shutdown_timeout=0.1)
    broker.confirms.clear()
    request = broker.send_request(a_request())
    await asyncio.wait_for(broker.publish_started.wait(), 5)

    await asyncio.wait_for(consumer.stop(), 1)

    assert request.state == "unacked"
    broker.confirms.set()
    await broker.settle()
