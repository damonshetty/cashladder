# Walk-forward backtest

Synthetic data. Personal portfolio project. Not a real treasury system.

Walk-forward MAE of cumulative uncertain cash. That error is the closing-balance error, because known flows and the opening balance cancel.

Pipeline `2`. Seed `20261206`. Origins scored `373`. Points scored `11190`. Refit stride `10` business days.

Nominal interval `80%`. Promotion margin `5%` MAE. Minimum coverage `70%`.

Metric leader: `fasttree` (`fasttree-1.0.0`). Production pin: `naive` (`naive-1.0.0`).

Example sign-off in the synthetic book. Not a live approval.

| Model | MAE | Pinball before | Coverage before | Pinball after | Coverage after |
| --- | ---: | ---: | ---: | ---: | ---: |
| Naive horizon mean | 196229.47 | 45588.44 | 76.88% | 48472.37 | 80.41% |
| Ridge calendar | 124712.56 | 29144.10 | 75.02% | 29423.40 | 79.70% |
| ML.NET FastTree | 88443.12 | 23278.18 | 74.50% | 23761.15 | 79.58% |

## Interval calibration

Before is the residual 10th/90th percentile band. After adds the split-conformal adjustment. The served band stays the before band until a person signs a calibration that cleared the margin.

- `naive`: outcome `rejected_margin`. Coverage does not move at least 3 points closer to the 80% band, so the adjustment is not used.
- `statistical`: outcome `pending_signoff`. The calibrated band is closer to 80% and pinball stays within 2%. A person still has to sign off before it is served.
- `fasttree`: outcome `rejected_margin`. Pinball loss is more than 2% worse, so the wider band is not used.

## Promotion

The opening pin is an example sign-off stored in the synthetic book. It is not a live approval. A challenger stays pending until a person signs it in the desk. Metrics alone do not move the pin.

- `fasttree` against `naive`: outcome `pending_signoff`, MAE improvement `54.93%`, margin met `True`, signed off `False`. The metrics clear the margin. A person still has to sign off before this model can serve.
- `statistical` against `fasttree`: outcome `rejected_margin`, MAE improvement `-41.01%`, margin met `False`, signed off `False`. MAE does not beat the incumbent by the required margin, so the challenger is not promoted.

## Champion by horizon

- Horizon 1: MAE 12344.64 over 1119 points.
- Horizon 2: MAE 13704.67 over 1119 points.
- Horizon 3: MAE 45322.53 over 1119 points.
- Horizon 4: MAE 63709.55 over 1119 points.
- Horizon 5: MAE 80852.59 over 1119 points.
- Horizon 6: MAE 100392.37 over 1119 points.
- Horizon 7: MAE 118597.44 over 1119 points.
- Horizon 8: MAE 135046.86 over 1119 points.
- Horizon 9: MAE 149031.33 over 1119 points.
- Horizon 10: MAE 165429.27 over 1119 points.

## Champion by fund

- `northwind`: MAE 118772.82 over 3730 points.
- `harbour`: MAE 42653.48 over 3730 points.
- `meridian`: MAE 103903.07 over 3730 points.

## Drift

Max PSI `8.223` (retrain). Rolling MAE `89960.46` (ratio `1.017`). Retrain recommended: `True`. Population stability on recent inputs is in the retrain band.
- `northwind` PSI net `7.416`, subscriptions `8.223`, redemptions `0.155`.
- `harbour` PSI net `0.120`, subscriptions `0.235`, redemptions `0.215`.
- `meridian` PSI net `0.205`, subscriptions `0.285`, redemptions `0.157`.

Champion origin errors stored: `373`. The drift page uses them for rolling forecast error over time.

