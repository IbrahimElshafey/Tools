-- Total spending per month, with the largest category in each
--
-- Expenses are grouped by CategoryGroup rather than by Category: a payment and its refund share one
-- group, so a refunded purchase does not show up as spending.

SELECT
	e.Month                                                        AS "Month",
	COUNT(DISTINCT e.CategoryGroup)                                AS "Groups",
	COUNT(*)                                                       AS "Rows",
	round(SUM(e.Debit), 2)                                         AS "Spent",
	round(SUM(e.Debit) / 30.0, 2)                                  AS "PerDay",
	(SELECT x.CategoryGroup
	 FROM v_expenses x
	 WHERE x.Month = e.Month
	 GROUP BY x.CategoryGroup
	 ORDER BY SUM(x.Debit) DESC
	 LIMIT 1)                                                      AS "TopGroup",
	(SELECT round(SUM(x.Debit), 2)
	 FROM v_expenses x
	 WHERE x.Month = e.Month
	 GROUP BY x.CategoryGroup
	 ORDER BY SUM(x.Debit) DESC
	 LIMIT 1)                                                      AS "TopAmount"
FROM v_expenses e
GROUP BY e.Month
ORDER BY e.Month;
