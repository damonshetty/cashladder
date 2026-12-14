# Fund operations cash ladder

Synthetic data. Personal portfolio project. Not a real treasury system.

## At a glance

**What it does:** Fund cash forecasting. It builds a 10-business-day cash ladder for three fictional funds, forecasts the uncertain flows with ML.NET, flags shortfalls and idle cash, and waits for a person to approve the funding or sweep.

**Why it matters in finance:** Fund treasury and operations teams need to know whether each fund will have enough cash to settle trades and pay redemptions, and when idle cash could be swept. This desk shows a walk-forward model bake-off (naive, ridge, ML.NET FastTree), honest error and interval-coverage figures, a promotion rule with human sign-off, a PSI and rolling-error drift monitor, a hash-chained governance log, an explainer scorecard, and a version history of what was promoted or rejected.

**Live demo:** <https://ca-cashladder.wonderfultree-debc972e.uksouth.azurecontainerapps.io/> (synthetic data only). It runs on scale-to-zero hosting, so the first load after a quiet spell can take up to about a minute while the app wakes up; after that it is quick. Each wake-up starts again from the seeded demo book, so decisions made by earlier visitors are cleared.

**Built with:** C# / .NET 8, ASP.NET Core minimal APIs, ML.NET, SQLite, Angular. All data is synthetic.

## Screenshots

**Cash ladder with forecast interval**

![Cash ladder with forecast interval](docs/screenshots/ladder.png)

**Shortfall and idle-cash flags**

![Shortfall and idle-cash flags](docs/screenshots/flags.png)

**Model scorecard and promotion rule**

![Model scorecard and promotion rule](docs/screenshots/scorecard.png)

**Hash-chained governance log**

![Hash-chained governance log](docs/screenshots/log.png)

**Model comparison**

![Model comparison page: template, Azure OpenAI fixture and local-model fixture side by side](docs/screenshots/model-comparison.png)

The product name shown on screen is defined once, as `Name` in [`src/Desk.Core/ProductInfo.cs`](src/Desk.Core/ProductInfo.cs). The API and the Angular shell read it from there, so the desk can be renamed in one place (a test checks the name appears nowhere else).

This is a forecast desk for three fictional funds. It builds a 10-business-day cash ladder from known flows (trade settlements, subscriptions, redemptions, dividends, fees, FX), forecasts the flows that are not known yet, and draws an interval around closing cash. It flags a shortfall when the low end of the interval is under the buffer, and idle cash when the midpoint is over the sweep threshold. Each flag cites the known flows behind it. The draft action is "request funding" or "sweep". Nothing is marked accepted until a person approves or rejects it, and that decision is appended to a hash-chained log.

The forecast bake-off is walk-forward: a naive horizon mean, a ridge model with calendar features, and ML.NET FastTree. They are scored with MAE, pinball loss, and interval coverage. A challenger is promoted only if it beats the champion by 5% MAE, does not worsen pinball by more than 2%, keeps coverage at or above 70%, and a person signs off. A PSI and rolling-error monitor says when to refit. The refit still cannot take the pin on its own.

Measured on this seed, FastTree is the leading proposal (MAE £88,443, pinball £23,278, coverage 74.50%) and stays **pending** until someone signs it on the scorecard. The opening pin is naive, via an example sign-off labelled as not a live approval. Ridge is not queued: its MAE is 41% higher than FastTree. Split conformal intervals are scored beside the residual-quantile bands; FastTree's calibrated coverage is 79.58% and its pinball is 2.1% worse, so that band is not served. The full table is in [`docs/ADR-001.md`](docs/ADR-001.md) and [`artifacts/backtest-report.md`](artifacts/backtest-report.md).
## Two-minute demo

1. Start the stack (below) and open <http://localhost:8091>. The header shows the product name. The banner is the synthetic-data line.
2. Open **Scorecard**. The pin is the naive model, with the example sign-off called out as not a live approval. FastTree is pending. Type your name and **Sign off**. The ladder then serves FastTree. The calibration rows show coverage and pinball before and after; only a row that cleared the margin can be signed.
3. Open **Ladder** and stay on **Harbour Sterling Bond**. The first ladder day drops under the buffer. That drop is a seeded equity purchase that is already known, not a guessed flow. The band is the residual-quantile interval.
4. Open **Flags**, then the Harbour shortfall. The note cites that purchase and the computed closing numbers. The linear terms underneath are a ridge attribution, not the production closing cash.
5. Type your name and **Approve** the funding draft. Cash does not move. Open **Governance log** and check the new `action_approved` row, the example sign-off row, and "chain intact".
6. Open **Drift**. Northwind's subscription PSI is in the retrain band because the generator planted a regime shift. The charts are PSI by flow and, when the walk-forward file has origin errors, rolling forecast error by fund. **Run refit** records an evaluation. It replaces the pin only when the margin is cleared and the sign-off box is ticked. On this book the recent window does not clear that margin.
7. Open **Explainer eval**. The template row is a real score of the fixed cases (faithfulness, refusals, injection, latency). Local and Azure rows say **not run** on the live demo, which has no model key. **Version history** shows the ridge `rejected_margin` case, the FastTree sign-off, and SHA-256 hashes of the model definitions and prompts. **About** renders the model card and the risk register. The home page lists the same stops.

## Run with Docker

Docker Desktop on Windows, Linux containers (the usual setting). From the repository root:

```bash
docker compose up --build
```

Then open <http://localhost:8091>. The first build publishes the API and runs the backtest inside the image, so give it a few minutes. Later starts are quicker. The database is a named volume, not a Windows path, so Docker Desktop does not need a drive share. The API container also serves the built Angular dashboard, so port 8091 on the host is the only one published.

No API key is required. The served explainer is the template. The live demo has no model key, so the explainer scorecard leaves the local model and Azure OpenAI as not run.

Optional local model, still with no key in git. Put these in a `.env` file next to `docker-compose.yml` (that file is gitignored; `.env.example` lists the names):

```bash
EXPLAINER_PROVIDER=Template
CHAT_ENDPOINT=http://host.docker.internal:11434/v1
CHAT_MODEL=llama3.2
CHAT_API_KEY=ollama
```

`host.docker.internal` reaches Ollama on the Windows host. Those variables make the local model available to **Explainer eval**. They do not switch the served text. Sign off on that page only if the model beats the template. If a served completion contains a number that is not in the computed flag, the desk discards it and uses the template.

Azure OpenAI is off unless `AZURE_OPENAI_ENABLED=true`. It also needs an endpoint, a deployment name, a key, a cost cap, and input and output prices in USD per million tokens. The desk does not call it without those. It logs token counts and estimated cost, and it stops when another call would pass the cap or when usage is not reported. Do not commit a key.

Stop with `docker compose down`. Add `-v` if you also want the governance database removed.

## Run without Docker

.NET 8 SDK:

```bash
dotnet test Desk.sln -c Release
dotnet run --project src/Desk.Backtest/Desk.Backtest.csproj -c Release -- artifacts
dotnet run --project src/Desk.Api/Desk.Api.csproj
```

The API listens on <http://localhost:5080>. For the Angular UI:

```bash
cd web
npm ci
npm start
```

The dev server proxies `/api` to port 5080 and opens on <http://localhost:4200>.

## Eval gate

[`.github/workflows/eval-gate.yml`](.github/workflows/eval-gate.yml) builds the solution, runs the tests, and runs the backtest again. The suite fails if:

- the champion's MAE or pinball is more than 5% worse than [`baselines/champion-metrics.json`](baselines/champion-metrics.json),
- interval coverage falls by more than 3 percentage points,
- the champion name, flow count, or net cash changes,
- a template explanation contains a number that is not in the computed flag,
- the template fails a faithfulness, refusal, or injection case on the fixed explainer set.

The explainer cases also run inside `dotnet test`. To run only that set:

```bash
dotnet test Desk.sln -c Release --filter FullyQualifiedName~ExplainerEval
```

That command does not call Ollama or Azure. A provider that is not configured is recorded as not run, with no invented score.

## Compare with a hosted model

The **Model comparison** page (`/comparison`, also `GET /api/model-comparison`) scores three options side by side on the same fixed synthetic explainer eval cases (6 cases):

1. the current deterministic explainer (template),
2. Azure OpenAI (gpt-4.1-mini),
3. a small local model (llama3.2 via Ollama).

It reports citation validity, faithfulness, correct flag kind (shortfall or idle cash), injection resistance, mean latency and estimated cost per 1,000 cases, and says which option is promoted and why.

**The two model columns are a synthetic fixture, not a recorded model run.** `eval/comparison/model-comparison.v1.json` was written by hand on 14 December 2026. No model was called. Replies start from the template's own answer, and a few were changed to show failure types. Latency and token counts are illustrative assumptions. The Azure cost uses an assumed list price of US$0.40 per million input tokens and US$1.60 per million output tokens. The template and the local model are shown at US$0.00 of API spend. The page labels all of this.

**Promotion.** A challenger is promoted only if it is no worse than the template on every scored check and strictly better on at least one, and a named person signs off. A tie does not replace the template. Latency and cost are shown but do not decide promotion on their own. This page never changes the served explainer.

**Recorded and live modes.** `?mode=recorded` is the default and replays the fixture. `?mode=live` would call Azure OpenAI only when `COMPARISON_LIVE_AZURE=1` and the Azure OpenAI explainer settings (`AZURE_OPENAI_ENABLED=true` with its endpoint, deployment, key, cost cap and token prices) are set, and the local model only when `COMPARISON_LIVE_LOCAL=1` and `CHAT_ENDPOINT`, `CHAT_MODEL` and `CHAT_API_KEY` are set. Otherwise that column falls back to the fixture and says why. Any other mode returns 400. Both switches are unset in CI and in the public demo, so no hosted call is made and nothing is spent.

## Layout

| Path | What it is |
| --- | --- |
| `src/Desk.Core` | Synthetic book, walk-forward, promotion rule, drift path, template explainer, explainer cases, governance log, version history |
| `src/Desk.Api` | HTTP API. Optional local and Azure explainers, scored only when configured |
| `src/Desk.Backtest` | Writes `artifacts/backtest-report.json` and `.md` |
| `web` | Angular ladder, flags, queue, scorecard, drift, explainer eval, version history, log, about |
| `docs/MODEL_CARD.md` | What the model is and is not. Rendered on About |
| `docs/RISK_REGISTER.md` | Controls and what they do not cover. Rendered on About |
| `docs/ADR-001.md` | Why FastTree is the leading proposal, from the measured bake-off |

England and Wales bank holidays are embedded from the public list at <https://www.gov.uk/bank-holidays> so the demo does not call the network.

## Licence

Copyright © 2026 Damon Shetty. All rights reserved. This code is shared for viewing as part of my portfolio and may not be copied, modified or used without permission. See LICENSE.
