import asyncio
import logging
import time
import uuid
from concurrent.futures import Executor
from datetime import datetime, timezone

import aio_pika
from pydantic import ValidationError

from .model import Scorer
from .schemas import ModerationRequest, ModerationResult

logger = logging.getLogger(__name__)

EXCHANGE = "moderation"
REQUEST_QUEUE = "moderation.requests"
REQUEST_KEY = "request"
DEAD_LETTER_QUEUE = "moderation.requests.dlq"
RESULT_QUEUE = "moderation.results"
RESULT_KEY = "result"
DELIVERY_LIMIT = 5
PUBLISH_TIMEOUT = 30
# below the ten seconds docker waits before it kills the container
SHUTDOWN_TIMEOUT = 8


class ModerationConsumer:
    def __init__(self, scorer: Scorer, executor: Executor, connection, prefetch_count: int,
                 redelivery_delay: float = 1.0, shutdown_timeout: float = SHUTDOWN_TIMEOUT):
        self._scorer = scorer
        self._executor = executor
        self._connection = connection
        self._prefetch_count = prefetch_count
        self._redelivery_delay = redelivery_delay
        self._shutdown_timeout = shutdown_timeout
        self._in_flight: set[asyncio.Task] = set()
        self._channel = None
        self._exchange = None
        self._queue = None
        self._consumer_tag = None

    @property
    def connected(self) -> bool:
        return (self._consumer_tag is not None
                and not self._connection.is_closed
                and self._connection.connected.is_set())

    async def start(self) -> None:
        self._channel = await self._connection.channel(publisher_confirms=True, on_return_raises=True)
        await self._channel.set_qos(prefetch_count=self._prefetch_count)

        self._exchange = await self._channel.declare_exchange(EXCHANGE, aio_pika.ExchangeType.DIRECT, durable=True)
        await self._declare_queue(DEAD_LETTER_QUEUE)
        results = await self._declare_queue(RESULT_QUEUE)
        await results.bind(self._exchange, RESULT_KEY)
        self._queue = await self._declare_queue(REQUEST_QUEUE, {
            "x-delivery-limit": DELIVERY_LIMIT,
            "x-dead-letter-exchange": "",
            "x-dead-letter-routing-key": DEAD_LETTER_QUEUE,
        })
        await self._queue.bind(self._exchange, REQUEST_KEY)

        self._consumer_tag = await self._queue.consume(self._on_message)

    async def stop(self) -> None:
        # cancel blocks until reconnected so it is skipped while the broker is down
        broker_up = self.connected
        consumer_tag, self._consumer_tag = self._consumer_tag, None
        try:
            async with asyncio.timeout(self._shutdown_timeout):
                if broker_up:
                    await self._queue.cancel(consumer_tag)
                if self._in_flight:
                    await asyncio.wait(self._in_flight)
                if self._channel is not None:
                    await self._channel.close()
        except TimeoutError:
            logger.warning("shutdown timed out and unacked requests will be redelivered")

    async def _declare_queue(self, name: str, arguments: dict | None = None):
        return await self._channel.declare_queue(
            name, durable=True, arguments={"x-queue-type": "quorum"} | (arguments or {}))

    async def _on_message(self, message) -> None:
        task = asyncio.current_task()
        self._in_flight.add(task)
        try:
            await self._handle(message)
        finally:
            self._in_flight.discard(task)

    async def _handle(self, message) -> None:
        started = time.perf_counter()
        try:
            request = ModerationRequest.model_validate_json(message.body)
        except ValidationError as exc:
            # only locations and types because the input holds comment text
            logger.warning("dead-lettering invalid request correlation_id=%s errors=%s",
                           message.correlation_id, [(e["loc"], e["type"]) for e in exc.errors()])
            await message.reject(requeue=False)
            return

        result = await self._score(request, started)

        try:
            await self._publish(result)
        except Exception:
            logger.warning("publishing result failed comment_id=%s attempt=%s correlation_id=%s",
                           request.comment_id, request.moderation_attempt_id, request.correlation_id,
                           exc_info=True)
            await asyncio.sleep(self._redelivery_delay)
            # reject and not nack because newer rabbitmq does not count a nack towards the delivery limit
            await message.reject(requeue=True)
            return

        await message.ack()
        logger.info("%s comment_id=%s version=%s attempt=%s correlation_id=%s harmful=%s windows=%s ms=%s",
                    result.outcome, result.comment_id, result.comment_version, result.moderation_attempt_id,
                    result.correlation_id, result.harmful, result.windows, result.processing_ms)

    async def _score(self, request: ModerationRequest, started: float) -> ModerationResult:
        def result(**fields) -> ModerationResult:
            return ModerationResult(
                message_id=str(uuid.uuid4()),
                moderation_attempt_id=request.moderation_attempt_id,
                comment_id=request.comment_id,
                comment_version=request.comment_version,
                correlation_id=request.correlation_id,
                scored_at=datetime.now(timezone.utc),
                processing_ms=round((time.perf_counter() - started) * 1000),
                **fields,
            )

        try:
            scores = await asyncio.get_running_loop().run_in_executor(
                self._executor, self._scorer.score, request.text)
            return result(outcome="scored", **scores)
        except Exception as exc:
            logger.exception("scoring failed comment_id=%s attempt=%s correlation_id=%s",
                             request.comment_id, request.moderation_attempt_id, request.correlation_id)
            return result(outcome="failed", model_version=self._scorer.version,
                          error=f"{type(exc).__name__}: {exc}"[:500])

    async def _publish(self, result: ModerationResult) -> None:
        await self._exchange.publish(
            aio_pika.Message(
                body=result.model_dump_json(by_alias=True).encode(),
                content_type="application/json",
                delivery_mode=aio_pika.DeliveryMode.PERSISTENT,
                message_id=result.message_id,
                correlation_id=result.correlation_id,
            ),
            routing_key=RESULT_KEY,
            timeout=PUBLISH_TIMEOUT,
        )
