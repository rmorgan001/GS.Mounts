"""Makes svd-fixtures.json: reference solutions from LAPACK (NumPy), for JacobiSvdTests.
Run: python make-svd-fixtures.py   (needs numpy). The fixtures are checked in; this is how they were made."""
import json
import numpy as np

rng = np.random.default_rng(20261221)
cases = []

def add(name, a, b):
    x = np.linalg.lstsq(a, b, rcond=None)[0]
    s = np.linalg.svd(a, compute_uv=False)
    cases.append(dict(name=name, rows=a.shape[0], cols=a.shape[1], a=a.ravel().tolist(), b=b.tolist(), x=x.tolist(), s=s.tolist()))

add("random 12x4", rng.normal(size=(12, 4)), rng.normal(size=12))
add("random 40x6", rng.normal(size=(40, 6)), rng.normal(size=40))
add("random 6x6", rng.normal(size=(6, 6)), rng.normal(size=6))
a = rng.normal(size=(30, 6)) * np.array([1, 1, 1e-2, 1, 1e-3, 1])  # unequal column scales, condition about 1e3 to 1e4
add("uneven column scales 30x6", a, rng.normal(size=30))
h = np.array([[1.0 / (i + j + 1) for j in range(5)] for i in range(10)])  # Hilbert-like, condition about 1e5
add("hilbert-like 10x5", h, h @ np.arange(1, 6, dtype=float) + 1e-6 * rng.normal(size=10))
add("tall 200x6", rng.normal(size=(200, 6)), rng.normal(size=200))

with open("svd-fixtures.json", "w") as f:
    json.dump(cases, f)
