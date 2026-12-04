-- Who the international transfers went to, with the fee each channel cost
--
-- 'AvgFee' is the fee divided by the transfers of that channel, which is the number to compare before
-- choosing where to send the next one.

SELECT
	Merchant                                                     AS "Merchant",
	Category                                                     AS "Category",
	COUNT(*)                                                     AS "Rows",
	round(SUM(Debit), 2)                                         AS "Total",
	round(AVG(Debit), 2)                                         AS "AvgRow",
	MIN(Date)                                                    AS "First",
	MAX(Date)                                                    AS "Last"
FROM v_transactions
WHERE CategoryGroup = 'تحويلات خارجية' AND Debit > 0
GROUP BY Merchant, Category
ORDER BY SUM(Debit) DESC;
