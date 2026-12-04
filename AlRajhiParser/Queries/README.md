# Queries

Every `.sql` file here is one question about the statement database. The tool runs them with
`--report` and prints each result as tab-separated columns, so a result can be pasted straight into a
spreadsheet.

```
AlRajhiParser --report                 run every query
AlRajhiParser --report expenses        run the files whose name contains 'expenses'
AlRajhiParser --report savings transfers
AlRajhiParser --report all
AlRajhiParser --report "D:\path\statements.db" expenses
```

Without a database file the newest `*.db` next to the executable, in the current directory or in
`Database:Folder` is used, so the short form is the usual one.

The files also run unchanged in any SQLite client (`sqlite3`, DB Browser for SQLite, the SQLite
extension for VS Code). Start with `01_views.sql`: it creates the views the other files read.

## The same answers as a PDF

`--report` prints; `--report-pdf` draws. One command, one file, every answer above as a chart or a
table instead of a wall of columns:

```
AlRajhiParser --report-pdf                       write Reports\AlRajhiReport_<timestamp>.pdf
AlRajhiParser --report-pdf D:\out\2026.pdf       choose the file
AlRajhiParser --report-pdf statements.db D:\out\2026.pdf
```

The PDF is written next to the database in a `Reports` folder. It answers the questions in the same
order the files below do - overview, expenses by category, group and month, merchants, savings,
transfers at home and abroad, refunds against payments, the yearly summary, the reconciliation and
the rows still waiting for a rule - so a figure in the PDF and a figure from the SQL can never
disagree: both read the same `Flow`, `CategoryGroup` and `Category` columns.

The pages are drawn with GDI+ and embedded as images. That is deliberate: a PDF text API prints
Arabic unjoined and in visual order, and every category name here is Arabic. The cost is that the
text in the PDF cannot be selected; the gain is that it can be read.

## The columns

| Column | Meaning |
|---|---|
| `Account` | The statement account number |
| `Date`, `Time` | `yyyy-MM-dd` and `HH:mm:ss` |
| `Month`, `Year` | `yyyy-MM` and `yyyy` (views only) |
| `Type` | The statement's own classification row |
| `Note`, `Description` | The note and the whole details block |
| `Amount` | Signed: negative left the account, positive came in |
| `Balance` | The running balance printed on the statement |
| `Debit`, `Credit` | The same amount as two positive columns (views only) |
| `Category` | What the money was for |
| `CategoryGroup` | The bucket opposite categories share, so a payment and its refund net out |
| `Flow` | `Expense`, `Income`, `Transfer`, `Savings`, `Refund`, `Fee`, `Cash`, `Uncategorized` |
| `Merchant` | The merchant name taken out of the note |

`Flow = 'Uncategorized'` means no rule named the row. The spending reports leave those rows out rather
than pretend they are a category, and `02_uncategorized.sql` lists them: it is the work list for the
rules in `appsettings.json`.

A card or internet payment whose merchant matched no rule still counts as spending: it lands in
`مشتريات نقاط البيع` or `مشتريات إنترنت` (group `مشتريات`), so a month is never understated.
`04_pos_review.sql` lists the merchants behind those rows, biggest first - each one that repeats is a
rule worth adding.

## The files

| File | Question |
|---|---|
| `01_views.sql` | Setup: creates `v_transactions`, `v_expenses`, `v_income`, `v_uncategorized` |
| `02_uncategorized.sql` | Which merchants still have no rule, biggest first |
| `03_uncategorized_by_month.sql` | How much is still uncategorized each month |
| `04_pos_review.sql` | The merchants behind the unnamed card purchases, biggest first |
| `05_expenses_by_month_category.sql` | Expenses per month and category |
| `06_expenses_by_month.sql` | Total spending per month, with the biggest category |
| `07_expenses_by_category.sql` | Spending per category, with the monthly average |
| `08_monthly_cashflow.sql` | Income, expenses, refunds, fees, savings and transfers per month |
| `09_savings.sql` | What was put aside and taken back per month |
| `10_savings_moves.sql` | Every savings movement, for tracing one amount |
| `11_internal_transfers.sql` | Transfers between the holder's own accounts, which should net to zero |
| `12_international_transfers.sql` | What was sent abroad and what it cost, per month |
| `13_transfers_by_counterparty.sql` | Who the international transfers went to |
| `14_refunds_vs_payments.sql` | Every opposite pair, paid against returned |
| `15_yearly_summary.sql` | The yearly view of the cash flow |
| `16_top_merchants.sql` | The merchants that took the most money |
| `17_reconciliation.sql` | Do the movements add up to the balances the statement printed |

## Adding a query

Write one `SELECT`, put the question in the first `--` line (that line is the printed title) and drop
the file in this folder. The name decides the order and the `--report <word>` selector, so number the
file with the next free prefix (`01`, `02`, `03`, ...) and it runs in that position.
