# Model card

Synthetic data. Personal portfolio project. Not a real treasury system.

This card covers the cash-ladder forecast. It is not a live treasury model.

## What it is for

The model forecasts the **uncertain** part of cash for three fictional funds over the next 10 business days. Known flows (trades already booked, fees already accrued, anything whose knowledge date has passed) are added as figures, not predicted. The desk uses the closing-cash interval to flag a shortfall against a buffer or idle cash against a sweep threshold. A forecast never moves cash. A person approves or rejects the draft funding or sweep.

## What it is not for

It is not a pricing model, a liquidity-coverage model, a client-money calculation, or an input to a real payment. The book is generated. The regime shift, month-end redemptions, and dividend dates are planted so the bake-off has something to find.

## Data

- Generator seed `20261206`. History from 2024-12-02 through 2026-12-04. 7,218 flows. Net flow total £39,491,020.28.
- Funds: Northwind UK Equity (GBP, dividends, a subscription regime shift on 2025-12-01), Harbour Sterling Bond (GBP), Meridian Global Equity (GBP, dividends and FX).
- Calendars: weekends off, plus England and Wales bank holidays from the public gov.uk list, embedded so the demo needs no network. Settlements are T+2 on that calendar.
- No client, custodian, account, or market data.

## How a forecast is locked

At an origin date the label for horizon *h* is the sum of flows on the next *h* business days whose knowledge date is still in the future. The model is fit only on origins whose labels are already fully known. Residual 10th and 90th percentiles from a 36-origin calibration tail become the interval, widened just enough to contain the midpoint. Models refit every 10 business days. The first scored origin is business-day index 126. This run scored **373 origins** and **11,190** points (3 funds × 10 horizons).

## Models in the bake-off

| Model | Version | MAE (£) | Pinball, mean of 0.1 and 0.9 (£) | Pinball at the median (£) | Interval coverage |
| --- | --- | ---: | ---: | ---: | ---: |
| Naive horizon mean | naive-1.0.0 | 196,229.47 | 45,588.44 | 98,114.73 | 76.88% |
| Ridge calendar | statistical-1.0.0 | 124,712.56 | 29,144.10 | 62,356.28 | 75.02% |
| ML.NET FastTree | fasttree-1.0.0 | 88,443.12 | 23,278.18 | 44,221.56 | 74.50% |

Primary metric: walk-forward MAE of cumulative uncertain cash. That is the same number as closing-balance error, because the opening balance and the known flows cancel. Nominal interval: 80%.

FastTree by horizon (MAE): day 1 £12,345, day 2 £13,705, then £45,323, £63,710, £80,853, £100,392, £118,597, £135,047, £149,031, and day 10 £165,429. Near days are mostly known settlements, so the uncertain residual is small. The band widens with the horizon. By fund, FastTree MAE is £118,773 (Northwind), £42,653 (Harbour), £103,903 (Meridian).

## Production pin

The opening pin is `naive-1.0.0`. The book stores one example sign-off for it, labelled "Example sign-off in the synthetic book. Not a live approval." The bake-off does not sign a model.

A challenger is promoted only if its MAE is at least 5% lower, its pinball loss is not more than 2% worse, its interval coverage is at least 70%, and a person signs off on the scorecard.

- FastTree against naive: MAE improvement **54.93%**, coverage 74.50%, margin met, **pending_signoff**. The ladder keeps serving naive until that signature.
- Ridge against FastTree: MAE is **41.01% worse**, **rejected_margin**. Ridge does beat naive (about 36.4% lower MAE). That is not enough once a stronger proposal is already waiting.

## How the interval is calibrated

The "before" band is a residual quantile interval. Inside each walk-forward refit, and only on origins already in the past:

1. Fit the point forecast on the earlier part of the window.
2. On a calibration slice the point fit did not see, take the 10th and 90th percentiles of (actual − forecast), one pair per horizon. Adding those to a new forecast is the before band. For FastTree that band covered **74.50%** of later points. The target is 80%, so the band was narrow.

The "after" band is split conformal prediction, the same adjustment conformalised quantile regression uses:

1. Cut that past calibration slice in half by time. The first half estimates the 10/90 percentiles. The second half is held out from those percentiles.
2. On each second-half point, score the miss: `max(lower − actual, actual − upper)`. A point inside the band gets a negative score. A point outside gets the distance past the nearest edge.
3. Take one quantile of those scores. With n scores and a 20% miss rate, the rank is `ceil((n + 1) × 0.80)`, counted from the smallest score. Add that number to both ends of the band.

The origin being scored is always later than both halves. No future residual is used. The finite-sample rank is what keeps the calibration slice itself near 80% coverage; the test coverage is what we report.

| Model | Pinball before (£) | Coverage before | Pinball after (£) | Coverage after | Decision |
| --- | ---: | ---: | ---: | ---: | --- |
| Naive horizon mean | 45,588.44 | 76.88% | 48,472.37 | 80.41% | rejected_margin. The band moved 2.7 points closer to 80%, short of the 3-point margin |
| Ridge calendar | 29,144.10 | 75.02% | 29,423.40 | 79.70% | pending_signoff. Coverage moved 4.7 points closer and pinball rose 1.0%, inside the 2% slack |
| ML.NET FastTree | 23,278.18 | 74.50% | 23,761.15 | 79.58% | rejected_margin. Coverage moved 5.1 points closer, but pinball rose 2.1%, past the 2% slack |

An interval challenger is kept only when coverage moves at least 3 percentage points closer to 80%, pinball is not more than 2% worse, coverage stays at least 70%, and a person signs it. FastTree's calibrated band is the one that repairs the narrow leader interval, and the rule does not serve it. Ridge's calibrated band is waiting on the scorecard. Until a cleared calibration is signed, the ladder uses the before band.

## Drift and retrain

Inputs are compared with PSI: the first 252 business days against the latest 60.

- Northwind subscriptions PSI **8.22** (the planted regime). Net PSI 7.42. Redemptions 0.15.
- Harbour PSI stays under 0.25 on net, subscriptions, and redemptions.
- Meridian subscriptions PSI 0.28, just inside the retrain band, without a planted regime. Treat that as a watch item, not as a second story.
- Rolling MAE over the last 20 origins is £89,960, ratio **1.02** against the walk-forward MAE. The error has not blown out. The refits are keeping up.
- Retrain is still recommended, because PSI is the trigger at 0.25. The drift page plots PSI and rolling forecast error over time. A refit records an evaluation and replaces the pin only when it clears the same margin and someone signs.

## Explainer

Default explainer `template-1.0.0` prints only fields on the computed flag context. It needs no API key. A fixed case set scores it on numeric faithfulness, correct refusals, injection resistance, and latency. An optional local model (`CHAT_ENDPOINT`, `CHAT_MODEL`, `CHAT_API_KEY`) and an optional Azure OpenAI deployment can be scored the same way. Azure stays off unless `AZURE_OPENAI_ENABLED=true`, and it is not called without a cost cap and token prices. Token counts and estimated cost are logged. A provider that was not run is marked not run. An LLM replaces the template only if it beats the template on those safety rates and a person signs off. If a served completion contains any number that is not in the context, it is discarded and the template is used.

## Limits

- The served FastTree band covers **74.50%** against an 80% target. Split conformal lifts that to 79.58% and raises pinball by 2.1%, which the rule rejects. Do not describe the served band as an 80% interval.
- FastTree will not explain itself. The flag text uses a ridge attribution of the same features, labelled as an attribution of uncertain cash, not as the production closing number.
- The Northwind cash balance ends high because the planted regime raises subscriptions more than redemptions. That is a generator fact, not a forecast of a real fund.
- Metrics will change if the generator seed, the feature set, or the refit stride changes. The CI gate fails if the champion MAE or pinball rises by more than 5%, or coverage falls by more than 3 percentage points, or the champion name changes.
