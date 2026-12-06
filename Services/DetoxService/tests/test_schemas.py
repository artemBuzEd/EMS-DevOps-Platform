import json

import pytest
from pydantic import ValidationError

from app.schemas import ModerationRequest, ModerationResult

from .fakes import a_request


def test_request_round_trips_with_the_contract_field_names():
    request = ModerationRequest.model_validate_json(json.dumps(a_request()))

    assert json.loads(request.model_dump_json(by_alias=True)) == a_request()


def test_scored_result_round_trips_with_the_contract_field_names():
    wire = {
        "schema": 1,
        "message_id": "0d4f2f5e-3c0e-4a1b-9d55-6f3a8a1f0b11",
        "moderation_attempt_id": "5b8f6a1c-9a53-4d5a-8f2a-1c2d3e4f5a6b",
        "comment_id": 1234,
        "comment_version": 3,
        "outcome": "scored",
        "probabilities": {"hate": 0.0331, "offensive": 0.662, "neither": 0.3049},
        "harmful": 0.6951,
        "label": "offensive",
        "windows": 1,
        "model_version": "toxicity-v1",
        "scored_at": "2026-12-05T21:30:01Z",
        "processing_ms": 42,
        "error": None,
        "correlation_id": "c0ffee00-0000-4000-8000-000000000001",
    }

    result = ModerationResult.model_validate_json(json.dumps(wire))

    assert json.loads(result.model_dump_json(by_alias=True)) == wire


@pytest.mark.parametrize("field", list(a_request()))
def test_request_with_a_missing_field_is_invalid(field):
    body = a_request()
    del body[field]

    with pytest.raises(ValidationError):
        ModerationRequest.model_validate_json(json.dumps(body))


@pytest.mark.parametrize(
    "change",
    [{"schema": 2}, {"schema": "1"}, {"schema": True}, {"comment_id": "1234"}, {"comment_version": 3.5}, {"text": 5}],
)
def test_request_with_an_unknown_schema_or_wrong_type_is_invalid(change):
    with pytest.raises(ValidationError):
        ModerationRequest.model_validate_json(json.dumps(a_request() | change))
