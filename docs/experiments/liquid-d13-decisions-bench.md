# Experiment: `liquid/d1.3-ultra` Decision Model for Intent Routing & Single-Pass Rerank

> **Status:** Experimental branch (`exp/liquid-d13-decisions`, not merged into `main`, no PR opened).
> **Date:** 2026-12-09
> **Endpoint:** `POST https://openrouter.ai/api/alpha/decisions` (`model: "liquid/d1.3-ultra"`) — System-One decision model returning calibrated probabilities in a single forward pass with **0 output tokens** (`~$0.042 / 1M` input tokens).

## Motivation

In the server AI consultant (`AIConsultantService`), two blocking LLM calls dominate per-turn cost and TTFT:
1. **`Extract` (`openai/gpt-6-luna`)** runs on every turn (even pure chat follow-ups / greetings / thanks) for ~`2.8–3.2s` before `Chat` can start streaming.
2. **`Rerank` (`anthropic/claude-haiku-5.5`)** reads up to `40 × 800`-char Ukrainian candidate descriptions (~`13.3k` input tokens + ~`1k` completion/reasoning tokens), taking ~`5.3s` and `$0.00185` per call (up to 2× on live-search turns).

This branch wires [`IDecisionModelClient`](../../src/waterfall.Services/Llm/IDecisionModelClient.cs) / [`OpenRouterDecisionModelClient`](../../src/waterfall.Services/Llm/OpenRouterDecisionModelClient.cs) into [`AIConsultantService`](../../src/waterfall.Services/AIConsultantService.cs) with transparent fallback to the existing `Extract`/`Rerank` LLMs whenever no OpenRouter key is configured or the endpoint fails:
- **Intent gate before `Extract`:** `type: "choice"` (`"search"` vs `"chat"`). When `P(search) < 0.35`, skips `Extract`, DB search, `Rerank`, and live scraping completely and streams `Chat` directly (`SearchOutcome.NotSearched`).
- **Single-pass `Rerank`:** `type: "score"` (0–2 rubric) over all `N` candidates in **one** forward pass; filters to `score >= 1.0` and sorts by `(score DESC, P(2) DESC)`.

---

## Live Empirical Benchmark (OpenRouter, 2026-12-09)

All costs and token counts below are **actual OpenRouter-billed `usage` fields** against the same 40-vacancy Ukrainian catalog (19 fixture vacancies from `scripts/bench_byok_ai.py` + 21 realistic IT/non-IT distractors with 800-char descriptions).

### 1. Intent Router before `Extract` (`liquid/d1.3-ultra` — 8/8 = 100%)

| Utterance | Expected | Predicted | `P(search)` | Latency | Cost | Input Tokens |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: |
| `"Привіт, що ти вмієш?"` | `chat` | `chat` | `0.011` | `1.05s` *(cold)* | `$0.000009` | 210 |
| `"дякую, гарного вечора!"` | `chat` | `chat` | `0.010` | `0.29s` | `$0.000009` | 221 |
| `"ти дурак?"` | `chat` | `chat` | `0.019` | `0.35s` | `$0.000009` | 216 |
| `"Яка з цих вакансій найкраща для росту і що мені варто підтягнути?"` | `chat` | `chat` | `0.065` | `0.30s` | `$0.000010` | 240 |
| `"Шукаю віддалену роботу Python-розробником, досвід до року, зарплата від $1200"` | `search` | `search` | `0.986` | `0.32s` | `$0.000010` | 227 |
| `"а від 20 тисяч гривень?"` | `search` | `search` | `0.961` | `0.29s` | `$0.000009` | 221 |
| `"хочу багато спілкування з людьми"` | `search` | `search` | `0.906` | `0.61s` | `$0.000009` | 212 |
| `"А є щось по Rust у Львові, віддалено?"` | `search` | `search` | `0.975` | `0.32s` | `$0.000009` | 226 |

- **Separation:** every `chat` case `≤ 0.065`, every `search` case `≥ 0.906` (**0.84 probability margin**).
- **Speed & cost:** avg **`0.44s`** (~`0.30s` warm, **~10× faster** than `Extract`) and **`$0.000009`** (**~28× cheaper** than `Extract`).

### 2. Single-Pass 40-Candidate `Rerank` (`liquid/d1.3-ultra` vs `anthropic/claude-haiku-5.5`)

- **T1 query:** *"Шукаю віддалену роботу Python-розробником, досвід до року, зарплата від $1200"* (40 × 800-char Ukrainian candidates)
  - **`claude-haiku-5.5` (JSON Rerank):** `5.33s` · `13,274 in` / `1,042 out` *(772 reasoning)* · **`$0.001848`**
  - **`liquid/d1.3-ultra` (Decisions API):** **`2.21s`** *(2.4× faster)* · `14,894 in` / **`0 out`** · **`$0.000626`** *(3.0× cheaper)*
  - **Top scored candidates (zero position bias — found candidate #40 dead last):**
    - `#1` Junior Python Backend Developer (`NovaCloud`, Київ, remote, 6m, >=$1200) — **`score=1.998`**, `P(strong)=0.998`
    - `#2` Python Developer Junior/Strong Junior (`DataPulse UA`, Львів, remote, 12m, >=$1400) — **`score=1.997`**, `P(strong)=0.997`
    - `#40` Junior Python Automation Engineer (`AutoScale UA`, Київ, remote, 12m, >=$1250) — **`score=1.827`**, `P(strong)=0.838`
    - `#31` Data Analyst SQL/Python (`MarketPulse`, Київ, remote, 12m, >=$1500) — **`score=1.185`**, `P(strong)=0.276`
    - `#15` Junior AppSec / Pentester (`CyberShield UA`, Київ, remote, 12m, >=$1300) — **`score=0.913`**, `P(strong)=0.105`
    - Distractors (`Senior Python Architect`, `C++`, `Rust`) — **`score=0.009–0.013`**, `P(strong)=0.000`
- **T3 sparse miss:** *"А є щось по Rust у Львові, віддалено?"* (25 candidates, 0 exact matches)
  - **`liquid/d1.3-ultra`:** **`1.31s`** · `9,402 in / 0 out` · **`$0.000395`**
  - Highest score across all 25 candidates was **`0.480`** (`P(strong)=0.024`) — every distractor cleanly fell below `score >= 1.0`, returning 0 relevant picks and triggering live site search with zero false positives.

### 3. End-to-End Cost & Latency Comparison

Scaled to **1,000 × 8-step sessions** (3 search turns + 4 follow-up turns + 1 analysis pass; excludes Chromium live-scrape wall time):

| Setup | $/1k sessions | LLM Time (8 steps) | Follow-up Turn | Notes |
| :--- | :---: | :---: | :---: | :--- |
| Server pipeline (`#267` before `90cc2cd`) | `~$16.50` | `~75 s` | `$0.00244` · `10.9s` | Re-ran 40-cand `Rerank` on follow-ups |
| Server pipeline (`main` @ `90cc2cd`, `intent` in `Extract`) | `~$9.30` | `~54 s` | `$0.00051` · `5.3s` | Skips `Rerank` on chat turns, still runs `Extract` |
| **Server pipeline + `liquid/d1.3-ultra` (this branch)** | **`~$4.78`** | **`~34 s`** | **`$0.00026` · `2.45s`** | **Skips `Extract` + `Rerank` on chat; 3× cheaper Rerank** |
| Offline BYOK agent (`#259`, `claude-haiku-5.5` low) | `$7.82` | `40.6 s` | `$0.00051` · `3.9s` | 17/17 on `--hard` (`0%` KV cache on OpenRouter) |
| Offline BYOK agent (`#259`, `meta/muse-ember` med) | `$4.22` | `59.1 s` | — | 17/17 on `--hard` (`89%` KV cache) |
| Offline BYOK agent (`#259`, `openai/gpt-6-luna` low) | `$2.04` | `35.2 s` *(med)* | `$0.00015` · `1.7s` | 16/17 on `--hard` (`91%` KV cache) |

### Verification
- `dotnet test tests/waterfall.Services.Tests/waterfall.Services.Tests.csproj -c Release`: **284 passed, 0 failed, 1 skipped** (including 3 new tests in [`DecisionModelRoutingTests.cs`](../../tests/waterfall.Services.Tests/DecisionModelRoutingTests.cs)).
