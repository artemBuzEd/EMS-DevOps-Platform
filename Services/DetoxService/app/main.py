import asyncio
import logging
import os
from collections.abc import Awaitable, Callable
from concurrent.futures import ThreadPoolExecutor
from contextlib import asynccontextmanager
from dataclasses import dataclass

import aio_pika
import torch
from fastapi import FastAPI, HTTPException, Request, Response

from .consumer import ModerationConsumer
from .model import Scorer, ToxicityModel, expected_versions, installed_versions
from .schemas import PredictRequest, Scores
from .telemetry import configure_logging

logger = logging.getLogger(__name__)

WARM_UP_TEXT = "warm up"


@dataclass(frozen=True)
class Settings:
    model_dir: str
    model_version: str
    rabbitmq_url: str
    prefetch_count: int = 16
    torch_num_threads: int = 2

    @classmethod
    def from_env(cls) -> "Settings":
        return cls(
            model_dir=os.environ["MODEL_DIR"],
            model_version=os.environ["MODEL_VERSION"],
            rabbitmq_url=os.environ["RABBITMQ_URL"],
            prefetch_count=int(os.environ.get("PREFETCH_COUNT", cls.prefetch_count)),
            torch_num_threads=int(os.environ.get("TORCH_NUM_THREADS", cls.torch_num_threads)),
        )


def load_toxicity_model(settings: Settings) -> Scorer:
    torch.set_num_threads(settings.torch_num_threads)
    return ToxicityModel(settings.model_dir, settings.model_version)


class _Service:
    def __init__(self, settings: Settings, load_model, connect, retry_delay: float):
        self.settings = settings
        self.load_model = load_model
        self.connect = connect
        self.retry_delay = retry_delay
        # one worker because the tokenizer is not safe to share and torch already uses its own threads
        self.executor = ThreadPoolExecutor(max_workers=1, thread_name_prefix="inference")
        self.versions = {"installed": installed_versions(), "expected": expected_versions(settings.model_dir)}
        self.scorer: Scorer | None = None
        self.connection = None
        self.consumer: ModerationConsumer | None = None

    @property
    def healthy(self) -> bool:
        return self.scorer is not None and self.consumer is not None and self.consumer.connected

    async def run_inference(self, function, *args):
        return await asyncio.get_running_loop().run_in_executor(self.executor, function, *args)

    async def start(self) -> None:
        try:
            scorer = await self.run_inference(self.load_model, self.settings)
            await self.run_inference(scorer.score, WARM_UP_TEXT)
        except Exception:
            logger.exception("loading the model failed")
            return
        self.scorer = scorer
        logger.info("model %s is ready", scorer.version)
        await self._start_consumer()

    async def _start_consumer(self) -> None:
        while True:
            try:
                self.connection = await self.connect(self.settings.rabbitmq_url)
                consumer = ModerationConsumer(
                    self.scorer, self.executor, self.connection, self.settings.prefetch_count)
                await consumer.start()
                break
            except Exception as exc:
                logger.warning("broker not ready, retrying: %s: %s", type(exc).__name__, exc)
                await self._close_connection()
                await asyncio.sleep(self.retry_delay)
        self.consumer = consumer
        logger.info("consuming moderation requests")

    async def stop(self) -> None:
        try:
            if self.consumer is not None:
                await self.consumer.stop()
        finally:
            await self._close_connection()
            self.executor.shutdown(wait=False, cancel_futures=True)

    async def _close_connection(self) -> None:
        if self.connection is not None:
            await self.connection.close()
            self.connection = None


def _warn_on_version_differences(versions: dict) -> None:
    expected, installed = versions["expected"], versions["installed"]
    if not expected:
        logger.warning("no environment.json in the model folder, versions not checked")
    for name, version in expected.items():
        if installed.get(name) != version:
            logger.warning("version difference: %s installed %s, model expects %s",
                           name, installed.get(name), version)


def create_app(
    settings: Settings | None = None,
    load_model: Callable[[Settings], Scorer] = load_toxicity_model,
    connect: Callable[[str], Awaitable] = aio_pika.connect_robust,
    retry_delay: float = 5.0,
) -> FastAPI:
    @asynccontextmanager
    async def lifespan(app: FastAPI):
        service = _Service(settings or Settings.from_env(), load_model, connect, retry_delay)
        app.state.service = service
        _warn_on_version_differences(service.versions)
        # in the background so the probes answer while the model loads
        startup = asyncio.create_task(service.start())
        try:
            yield
        finally:
            startup.cancel()
            await asyncio.gather(startup, return_exceptions=True)
            await service.stop()

    app = FastAPI(title="Detox Service", lifespan=lifespan)

    def require_model(request: Request) -> tuple[_Service, Scorer]:
        service = request.app.state.service
        if service.scorer is None:
            raise HTTPException(503, "model is not loaded yet")
        return service, service.scorer

    @app.get("/alive")
    async def alive():
        return {"status": "alive"}

    @app.get("/health")
    async def health(request: Request, response: Response):
        if request.app.state.service.healthy:
            return {"status": "healthy"}
        response.status_code = 503
        return {"status": "unhealthy"}

    @app.get("/v1/model")
    async def model_info(request: Request):
        service, scorer = require_model(request)
        return {
            "model_version": scorer.version,
            "base_model": scorer.base_model,
            "labels": scorer.labels,
            "max_len": scorer.max_len,
            "logit_bias": scorer.logit_bias,
            "versions": service.versions,
        }

    @app.post("/v1/predict", response_model=Scores)
    async def predict(body: PredictRequest, request: Request):
        service, scorer = require_model(request)
        return await service.run_inference(scorer.score, body.text)

    return app


configure_logging()
app = create_app()
