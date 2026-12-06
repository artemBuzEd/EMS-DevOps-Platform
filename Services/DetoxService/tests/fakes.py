import asyncio
import json
import threading


def a_request(**changes) -> dict:
    return {
        "schema": 1,
        "message_id": "7f1c2b6e-1111-4222-8333-944445555666",
        "moderation_attempt_id": "5b8f6a1c-9a53-4d5a-8f2a-1c2d3e4f5a6b",
        "comment_id": 1234,
        "comment_version": 3,
        "text": "raw comment text",
        "requested_at": "2026-12-05T21:30:00Z",
        "correlation_id": "c0ffee00-0000-4000-8000-000000000001",
    } | changes


class StubScorer:
    version = "stub-v1"
    base_model = "stub-base"
    labels = ["hate", "offensive", "neither"]
    max_len = 128
    logit_bias = [-1.0, 0.5, 0.0]

    def __init__(self, error: Exception | None = None):
        self.error = error
        self.texts: list[str] = []
        self.threads: set[int] = set()

    def score(self, text: str) -> dict:
        self.texts.append(text)
        self.threads.add(threading.get_ident())
        if self.error:
            raise self.error
        return {
            "probabilities": {"hate": 0.0331, "offensive": 0.662, "neither": 0.3049},
            "harmful": 0.6951,
            "label": "offensive",
            "windows": 1,
            "model_version": self.version,
        }


class FakeMessage:
    def __init__(self, broker, queue, message):
        self.broker = broker
        self.queue = queue
        self.message = message
        self.body = message.body
        self.correlation_id = message.correlation_id
        self.delivery_count = 0
        self.state = "unacked"

    async def ack(self):
        self.state = "acked"
        self.broker.events.append("acked")

    async def reject(self, requeue=False):
        if requeue:
            self.delivery_count += 1
            if self.delivery_count <= self.queue.arguments["x-delivery-limit"]:
                self._redeliver()
                return
        self.state = "rejected"
        self.broker.dead_letter(self)

    async def nack(self, requeue=True):
        # newer rabbitmq does not count a nack against the delivery limit
        if requeue:
            self._redeliver()
            return
        await self.reject(requeue=False)

    def _redeliver(self):
        self.state = "unacked"
        self.broker.deliver(self)


class FakeQueue:
    def __init__(self, broker, name, durable, arguments):
        self.broker = broker
        self.name = name
        self.durable = durable
        self.arguments = arguments or {}
        self.messages: list = []
        self.deliveries: list[FakeMessage] = []
        self.callback = None

    async def bind(self, exchange, routing_key):
        self.broker.bindings[(exchange.name, routing_key)] = self.name

    async def consume(self, callback):
        self.callback = callback
        for delivery in self.deliveries:
            self.broker.deliver(delivery)
        return "consumer-1"

    async def cancel(self, consumer_tag):
        # aio-pika waits here for a lost connection to come back
        await self.broker.connections[-1].connected.wait()
        self.callback = None

    def bodies(self) -> list[dict]:
        return [json.loads(m.body) for m in self.messages]


class FakeExchange:
    def __init__(self, broker, name, type_, durable):
        self.broker = broker
        self.name = name
        self.type = type_
        self.durable = durable

    async def publish(self, message, routing_key, timeout=None):
        self.broker.events.append("publish started")
        self.broker.publish_started.set()
        await self.broker.confirms.wait()
        if self.broker.publish_failures > 0:
            self.broker.publish_failures -= 1
            raise ConnectionError("broker refused the publish")
        self.broker.route(self.name, routing_key, message)
        self.broker.events.append("confirmed")


class FakeChannel:
    def __init__(self, broker, publisher_confirms, on_return_raises):
        self.broker = broker
        self.publisher_confirms = publisher_confirms
        self.on_return_raises = on_return_raises
        self.prefetch_count = 0
        self.is_closed = False

    async def set_qos(self, prefetch_count):
        self.prefetch_count = prefetch_count

    async def declare_exchange(self, name, type_, durable=False):
        return self.broker.exchanges.setdefault(name, FakeExchange(self.broker, name, type_, durable))

    async def declare_queue(self, name, durable=False, arguments=None):
        return self.broker.queues.setdefault(name, FakeQueue(self.broker, name, durable, arguments))

    async def close(self):
        self.is_closed = True


class FakeConnection:
    def __init__(self, broker):
        self.broker = broker
        self.connected = asyncio.Event()
        self.connected.set()
        self.is_closed = False

    async def channel(self, publisher_confirms=True, on_return_raises=False):
        channel = FakeChannel(self.broker, publisher_confirms, on_return_raises)
        self.broker.channels.append(channel)
        return channel

    async def close(self):
        self.is_closed = True
        self.connected.clear()


class FakeBroker:
    def __init__(self):
        self.exchanges: dict[str, FakeExchange] = {}
        self.queues: dict[str, FakeQueue] = {}
        self.bindings: dict[tuple[str, str], str] = {}
        self.channels: list[FakeChannel] = []
        self.connections: list[FakeConnection] = []
        self.events: list[str] = []
        self.publish_failures = 0
        self.publish_started = asyncio.Event()
        self.confirms = asyncio.Event()
        self.confirms.set()
        self.tasks: set[asyncio.Task] = set()

    async def connect(self, url: str = "amqp://fake/") -> FakeConnection:
        connection = FakeConnection(self)
        self.connections.append(connection)
        return connection

    def route(self, exchange_name, routing_key, message):
        queue_name = self.bindings.get((exchange_name, routing_key)) if exchange_name else routing_key
        if queue_name is None:
            raise ConnectionError(f"unroutable message {exchange_name}/{routing_key}")
        self.queues[queue_name].messages.append(message)

    def send_request(self, body: dict | bytes, correlation_id: str | None = None) -> FakeMessage:
        raw = body if isinstance(body, bytes) else json.dumps(body).encode()
        queue = self.queues[self.bindings[("moderation", "request")]]
        message = type("Sent", (), {"body": raw, "correlation_id": correlation_id})()
        delivery = FakeMessage(self, queue, message)
        queue.deliveries.append(delivery)
        self.deliver(delivery)
        return delivery

    def deliver(self, delivery: FakeMessage):
        if delivery.queue.callback is None or delivery.state != "unacked":
            return
        task = asyncio.get_running_loop().create_task(delivery.queue.callback(delivery))
        self.tasks.add(task)

    def dead_letter(self, delivery: FakeMessage):
        arguments = delivery.queue.arguments
        self.route(arguments["x-dead-letter-exchange"], arguments["x-dead-letter-routing-key"], delivery.message)

    async def settle(self):
        async with asyncio.timeout(5):
            while self.tasks:
                task = self.tasks.pop()
                await task
