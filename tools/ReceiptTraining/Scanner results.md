# Receipt scanner evaluation

**35 of 41 lines classified correctly (85.4 %).**

Each of the 3 shops was tested with a model trained on the other shops. The 4 example receipts in `examples.tsv` measure how well the model labels text lines. Phone scans and camera recognition are outside this benchmark.

Each training fold also includes 68 synthetic lines from `retail-patterns.tsv`. These are excluded from all reported scores.

**0 of 4 printed totals** were classified as products.

The example dataset has changed since the beta baseline. A direct comparison requires the same labeled lines.

## Results by shop

| Held-out shop | Correct / tested | Accuracy |
|---|---:|---:|
| Coop | 8 / 10 | 80.0 % |
| Denner | 18 / 19 | 94.7 % |
| kkiosk | 9 / 12 | 75.0 % |

## Which lines were confused?

Read across a row to see how the model classified that kind of line. Bold numbers are correct predictions. A dash means there were no examples in that cell.

| Printed role ↓ / Predicted role → | Other | Product | Detail | Discount | Rounding | Total |
|---|---:|---:|---:|---:|---:|---:|
| Other | **19** | 3 | — | — | — | 1 |
| Product | 2 | **6** | — | — | — | — |
| Detail | — | — | **3** | — | — | — |
| Discount | — | — | — | **1** | — | — |
| Rounding | — | — | — | — | **2** | — |
| Total | — | — | — | — | — | **4** |
