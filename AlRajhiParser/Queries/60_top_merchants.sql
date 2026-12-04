-- The merchants that took the most money, with how often and when
--
-- 'Visits' counts the rows, so a coffee place can outrank a single big purchase and both are useful.
SELECT
	Merchant                       AS "Merchant",
	CategoryGroup                  AS "Group",
	Category                       AS "Category",
	COUNT(*)                       AS "Visits",
	round(SUM(Debit), 2)           AS "Spent",
	round(AVG(Debit), 2)           AS "AvgTicket",
	MIN(Date)                      AS "First",
	MAX(Date)                      AS "Last"
FROM v_expenses
GROUP BY Merchant, CategoryGroup, Category
ORDER BY SUM(Debit) DESC
LIMIT 50;
