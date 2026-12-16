# Receipt line training

In Visual Studio, expand **ReceiptTraining** in Solution Explorer and open **Scanner results.md**. Its Markdown preview shows the scores by shop, the errors by line type and the comparison with the 0.9.13 baseline. To refresh it, run the ReceiptTraining project with no arguments. Each test fold holds out one entire shop. The baseline comparison appears only when the labeled lines match the original benchmark.

The trainer supplements each training fold and the final export with `retail-patterns.tsv`. These synthetic, shop-independent examples cover tax letters, weighted products, quantities, discounts, cash rounding and prices with a currency symbol. Keep them separate from the benchmark and any contributed scans. They never count toward the reported accuracy. The same rule applies when supplying a custom dataset.

The app uses this classifier to recognize unfamiliar total rows when the sum of the products plus rounding and the printed tender amount both corroborate the total. ML Kit reads the text on Android. Exact product-name corrections are remembered per account and shop and sync with the user's vault. The optional shared correction model is described below.

Revision 2 used the 41 example lines plus 187 contributed lines kept outside the repository. With one shop held out at a time, the extended benchmark scored 185/228 overall and 19/19 on Denner, up from 178/228 and 9/19 in the first trial. The smaller, reproducible `examples.tsv` benchmark scored 35/41 overall and 18/19 on Denner. These are text classification results. Camera OCR and final basket accuracy require separate checks.

For a larger trial, supply a tab-separated file with the columns in `examples.tsv`. Keep rows in printed order, label OCR output from receipts contributed for training, and remove payment and loyalty identifiers. Use a revision higher than the published one. The following example exports a local candidate. The trainer compares the exported classifier with ML.NET before writing the model. ONNX export is also available by specifying an `.onnx` output path.

```powershell
dotnet run --project tools/ReceiptTraining -- tools/ReceiptTraining/examples.tsv artifacts/receipt-model-candidate.json 3
```

Review held-out shop results and test the parser on additional receipts before publishing a revision. To test a selected candidate as the bundled model, copy it to `firebase/receipt-model/receipt-model-v1.json`, run `dotnet build tests/FinanceChecks -c Debug --no-incremental` and then `dotnet run --project tests/FinanceChecks -c Debug --no-build`. Rebuilding ensures the checks embed the selected weights even when the copy retained an older timestamp.

The app bundles the file for offline use and checks for newer revisions once a day when opened or resumed. Deploy only the receipt site with `firebase deploy --only hosting:goblin-vault-receipts --project goblin-vault`. The hosting directory is public and should contain only the exported weights. Receipt photos, corrections and the training dataset belong outside that directory.

## Shared feedback and weekly results

In Settings → Account, each device can opt in to sharing scanner feedback. Only saved itemized reviews contribute. The app compares the fields actually shown in the editor with the saved products, prices, shop, date, rounding and total. A scan with several edits counts once. A scan saved as shown contributes to the denominator. The report shows the last four UTC weeks, starting on Monday. Percentages describe participating reviews and can change as offline devices reconnect or the mix of receipts changes.

The shared correction model learns votes for four OCR spelling patterns and for a possible total row. The latter also requires an equal tender and a reconciled basket. Each account has one vote per pattern per week across its devices. A pattern needs at least three supporting accounts within one week and at least 80% support over the four-week window. Updated clients derive the same decisions from the weekly counts. The bundled ML.NET line classifier continues to supply its existing predictions. Exact spelling preferences stay in the user's encrypted vault and take priority.

Firebase Realtime Database stores aggregate counts, private per-account weekly vote markers and random retry IDs under `scannerLearning/v1/weeks`. The review week is the week of confirmation. No receipt text, photos, amounts, product or merchant names, receipt identifiers or purchase dates are sent through this path. Signed-in devices can read pooled figures when at least three accounts contributed. Firebase administrators can see account-linked bookkeeping. The queue survives restarts, retries safely and is cleared when a device opts out. A device keeps at most 512 unsent reviews. Contributions are limited to 256 reviews per account per week and accepted for eight weeks including the current week. Updating the shared correction model requires neither a hosted training job nor a new model download.

Run the end-to-end feedback checks against the local database emulator after building FinanceChecks in Debug:

```powershell
firebase emulators:exec --only database --project demo-goblin-vault "dotnet tests/FinanceChecks/bin/Debug/net10.0/FinanceChecks.dll --scanner-emulator"
```
