"""burst.py N — poll getGameState until currentSongTimeMs >= 2000, then send
N Space press/release pairs as fast as the API allows; print final score/maxCombo."""
import json
import sys
import time

from api import rpc, state

n = int(sys.argv[1])
t0 = time.time()
while True:
    st = state()
    if st.get("stageType") == "Performance" and st.get("currentSongTimeMs", 0) >= 2000:
        break
    if time.time() - t0 > 120:
        raise SystemExit(f"burst: no Performance t>=2000 in 120s (last={st.get('stageType')})")
    time.sleep(0.001)

hit_t = time.time()
for _ in range(n):
    rpc("sendInput", {"type": 2, "data": "Space"})
    rpc("sendInput", {"type": 3, "data": "Space"})

time.sleep(0.6)  # let the game process the injected presses before reading judgements
st = state()
print(json.dumps({
    "score": st.get("score"),
    "maxCombo": st.get("maxCombo"),
    "currentSongTimeMs": st.get("currentSongTimeMs"),
    "stageType": st.get("stageType"),
    "burstSeconds": round(time.time() - hit_t, 3),
}))
