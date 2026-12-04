-- Yearly summary by money flow
--
-- The same view as the monthly cash flow, one year at a time, so the trend is readable without
-- scrolling through sixty months.

SELECT
	Year                                                      AS "Year",
	round(SUM(CASE WHEN Flow = 'Income'  THEN Credit END), 2)  AS "Income",
	round(SUM(CASE WHEN Flow = 'Expense' THEN Debit  END), 2)  AS "Expenses",
	round(SUM(CASE WHEN Flow = 'Refund'  THEN Credit END), 2)  AS "Refunds",
	round(SUM(CASE WHEN Flow = 'Fee'     THEN Debit  END), 2)  AS "Fees",
	round(SUM(CASE WHEN Flow = 'Cash'    THEN Debit  END), 2)  AS "Cash",
	round(SUM(CASE WHEN Flow = 'Savings' THEN Debit  END), 2)  AS "Saved",
	round(SUM(CASE WHEN Flow = 'Transfer' THEN Debit END), 2)  AS "Transferred",
	round(SUM(CASE WHEN Flow = 'Uncategorized' THEN Debit END), 2) AS "Unknown",
	round(SUM(Amount), 2)                                      AS "Net",
	round(SUM(CASE WHEN Flow = 'Income' THEN Credit END)
		  - SUM(CASE WHEN Flow = 'Expense' THEN Debit END)
		  - SUM(CASE WHEN Flow = 'Fee' THEN Debit END), 2)     AS "Kept",
	round(100.0 * (SUM(CASE WHEN Flow = 'Income' THEN Credit END)
		  - SUM(CASE WHEN Flow = 'Expense' THEN Debit END))
		  / NULLIF(SUM(CASE WHEN Flow = 'Income' THEN Credit END), 0), 1) AS "KeptPct"
FROM v_transactions
GROUP BY Year
ORDER BY Year;
