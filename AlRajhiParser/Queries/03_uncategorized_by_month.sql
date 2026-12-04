-- How much is still uncategorized, per month
--
-- The share column is the number to watch: it should fall as rules are added.

SELECT
	Month                                                       AS "Month",
	COUNT(*)                                                    AS "Rows",
	SUM(Flow = 'Uncategorized')                                 AS "Open",
	round(100.0 * SUM(Flow = 'Uncategorized') / COUNT(*), 1)    AS "OpenPct",
	round(SUM(CASE WHEN Flow = 'Uncategorized' THEN Debit END), 2)  AS "OpenOut",
	round(SUM(CASE WHEN Flow = 'Uncategorized' THEN Credit END), 2) AS "OpenIn",
	round(SUM(Debit), 2)                                        AS "AllOut",
	round(SUM(Credit), 2)                                       AS "AllIn"
FROM v_transactions
GROUP BY Month
ORDER BY Month;
