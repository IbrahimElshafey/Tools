-- Money in, money out and what it was, per month
--
-- Net is every movement added up, so it is what the balance did that month. Income minus expenses is
-- the saving rate the two columns below it measure: 'Kept' leaves out the transfers between the
-- holder's own accounts and the savings moves, which only shuffle money around.

SELECT
	Month                                                    AS "Month",
	round(SUM(CASE WHEN Flow = 'Income'   THEN Credit END), 2) AS "Income",
	round(SUM(CASE WHEN Flow = 'Expense'  THEN Debit  END), 2) AS "Expenses",
	round(SUM(CASE WHEN Flow = 'Refund'   THEN Credit END), 2) AS "Refunds",
	round(SUM(CASE WHEN Flow = 'Fee'      THEN Debit  END), 2) AS "Fees",
	round(SUM(CASE WHEN Flow = 'Cash'     THEN Debit  END), 2) AS "Cash",
	round(SUM(CASE WHEN Flow = 'Savings'  THEN Debit  END), 2) AS "Saved",
	round(SUM(CASE WHEN Flow = 'Savings'  THEN Credit END), 2) AS "UnSaved",
	round(SUM(CASE WHEN Flow = 'Transfer' THEN Debit  END), 2) AS "SentAway",
	round(SUM(CASE WHEN Flow = 'Transfer' THEN Credit END), 2) AS "Received",
	round(SUM(CASE WHEN Flow = 'Uncategorized' THEN Debit END), 2) AS "UnknownOut",
	round(SUM(Amount), 2)                                    AS "Net",
	round(SUM(CASE WHEN Flow = 'Income' THEN Credit END)
		  - SUM(CASE WHEN Flow = 'Expense' THEN Debit END)
		  - SUM(CASE WHEN Flow = 'Fee' THEN Debit END), 2)   AS "Kept"
FROM v_transactions
GROUP BY Month
ORDER BY Month;
