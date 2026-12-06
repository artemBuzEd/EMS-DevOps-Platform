from datetime import datetime
from typing import Annotated, Literal

from pydantic import AfterValidator, BaseModel, ConfigDict, Field, StrictInt, StrictStr

SchemaVersion = Annotated[int, Field(alias="schema", strict=True, ge=1, le=1)]


def _fits_amqp_property(value: str) -> str:
    if len(value.encode()) > 255:
        raise ValueError("longer than 255 bytes")
    return value


CorrelationId = Annotated[StrictStr, AfterValidator(_fits_amqp_property)]


class _Message(BaseModel):
    model_config = ConfigDict(validate_by_name=True, protected_namespaces=())


class ModerationRequest(_Message):
    schema_version: SchemaVersion
    # ids are echoed back untouched so they stay plain strings
    message_id: StrictStr
    moderation_attempt_id: StrictStr
    comment_id: StrictInt
    comment_version: StrictInt
    text: StrictStr
    requested_at: datetime
    correlation_id: CorrelationId


class Probabilities(BaseModel):
    hate: float
    offensive: float
    neither: float


class Scores(_Message):
    probabilities: Probabilities
    harmful: float
    label: str
    windows: int
    model_version: str


class ModerationResult(_Message):
    schema_version: SchemaVersion = 1
    message_id: str
    moderation_attempt_id: str
    comment_id: int
    comment_version: int
    outcome: Literal["scored", "failed"]
    probabilities: Probabilities | None = None
    harmful: float | None = None
    label: str | None = None
    windows: int | None = None
    model_version: str
    scored_at: datetime
    processing_ms: int
    error: str | None = None
    correlation_id: str


class PredictRequest(BaseModel):
    text: StrictStr
