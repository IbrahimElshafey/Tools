-- Spending per category over the whole history, with the monthly average
--
-- Months are counted from the first to the last row of the category, so a category that only started
-- last month is not averaged down by years of zeros.

SELECT
	Category                                              AS "Category",
	CategoryGroup                                         AS "Group",
	COUNT(*)                                              AS "Rows",
	round(SUM(Debit), 2)                                  AS "Total",
	round(AVG(Debit), 2)                                  AS "AvgRow",
	MIN(Month)                                            AS "FirstMonth",
	MAX(Month)                                            AS "LastMonth",
	(julianday(substr(MAX(Date), 1, 7) || '-01')
	 - julianday(substr(MIN(Date), 1, 7) || '-01')) / 30.44 + 1 AS "Months",
	round(SUM(Debit) / ((julianday(substr(MAX(Date), 1, 7) || '-01')
	 - julianday(substr(MIN(Date), 1, 7) || '-01')) / 30.44 + 1), 2) AS "PerMonth"
FROM v_expenses
GROUP BY Category, CategoryGroup
ORDER BY SUM(Debit) DESC;
