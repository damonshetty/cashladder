# Walk-forward backtest

Synthetic data. Personal portfolio project. Not a real treasury system.

Walk-forward MAE of cumulative uncertain cash. That error is the closing-balance error, because known flows and the opening balance cancel.

Pipeline `1`. Seed `20261206`. Origins scored `373`. Points scored `11190`. Refit stride `10` business days.

Nominal interval `80%`. Promotion margin `5%` MAE. Minimum coverage `70%`.

Production champion: `fasttree` (`fasttree-1.0.0`).

| Model | MAE | Pinball (0.1/0.9) | Pinball at median | Interval coverage | Points |
| --- | ---: | ---: | ---: | ---: | ---: |
| Naive horizon mean | 196229.47 | 45588.44 | 98114.73 | 76.88% | 11190 |
| Ridge calendar | 124712.56 | 29144.10 | 62356.28 | 75.02% | 11190 |
| ML.NET FastTree | 88443.12 | 23278.18 | 44221.56 | 74.50% | 11190 |

## Promotion

Production starts on the naive incumbent. The seeded operations role signs the lower-MAE challenger only when it clears the margin. The other challenger is submitted with no signature, so it cannot be promoted by the metrics alone.

- `fasttree` against `naive`: outcome `promoted`, MAE improvement `54.93%`, margin met `True`, signed off `True`. The challenger beat the incumbent by the margin and a person signed off.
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

