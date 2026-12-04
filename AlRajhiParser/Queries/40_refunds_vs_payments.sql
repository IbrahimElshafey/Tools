-- Opposite pairs: what was paid against what came back
--
-- A refund and the payment it reverses share a CategoryGroup, so each group nets out here. A group
-- whose net is close to zero over the whole history was fully refunded; a large positive 'Net' with
-- a small 'Paid' is a group that is really income, and the rules should say so.

SELECT
	CategoryGroup                                                AS "Group",
	SUM(Debit > 0)                                               AS "OutRows",
	round(SUM(Debit), 2)                                         AS "Paid",
	SUM(Credit > 0)                                              AS "InRows",
	round(SUM(Credit), 2)                                        AS "Back",
	round(SUM(Amount), 2)                                        AS "Net",
	group_concat(DISTINCT Category)                              AS "Categories"
FROM v_transactions
WHERE Flow IN ('Expense', 'Refund', 'Fee', 'Income', 'Cash')
GROUP BY CategoryGroup
HAVING SUM(Debit) > 0 AND SUM(Credit) > 0
ORDER BY SUM(Amount) DESC;
