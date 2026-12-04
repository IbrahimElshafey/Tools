-- Expenses per month and category: the main spending report
--
-- One line per month and category, biggest months first. Uncategorized rows are left out on purpose
-- (they are counted by 03_uncategorized_by_month.sql), so the totals here only cover money a rule
-- actually named.

SELECT
	Month                        AS "Month",
	CategoryGroup                AS "Group",
	Category                     AS "Category",
	COUNT(*)                     AS "Rows",
	round(SUM(Debit), 2)         AS "Spent",
	round(SUM(Debit) / COUNT(*), 2) AS "Avg"
FROM v_expenses
GROUP BY Month, CategoryGroup, Category
ORDER BY Month DESC, SUM(Debit) DESC;
