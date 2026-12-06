import pytest

from app.model import clean_text


@pytest.mark.parametrize(
    ("raw", "expected"),
    [
        ("RT @bob: You're worthless &amp; see http://x.com/a?b=1", "@user: You're worthless & see http"),
        ("@anna @mike @john the DJ set was sick!!!", "@user the DJ set was sick!!!"),
        ("Tickets cost <number> dollars <happy>", "Tickets cost 0 dollars"),
        ("Great   event,\n\nthanks   www.example.org", "Great event, thanks http"),
        ("Parking was hell 😡 &lt;3", "Parking was hell 😡 <3"),
        ("RTX graphics demo was cool", "RTX graphics demo was cool"),
        ("   ", ""),
    ],
)
def test_clean_text(raw, expected):
    assert clean_text(raw) == expected
