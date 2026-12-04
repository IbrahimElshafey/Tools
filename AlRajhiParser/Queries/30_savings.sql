-- Savings: what was put aside and what was taken back, per month
--
-- The automatic savings transfer shows up twice in a statement - once leaving the current account and
-- once arriving in the savings account - so a month nets to zero when both accounts are in the
-- database. 'PutIn' counts only the outgoing side, so it never double counts the move.

SELECT
	Month                                                       AS "Month",
	SUM(Debit > 0)                                              AS "OutRows",
	round(SUM(Debit), 2)                                        AS "PutIn",
	SUM(Credit > 0)                                             AS "InRows",
	round(SUM(Credit), 2)                                       AS "TookOut",
	round(SUM(Amount), 2)                                       AS "Net"
FROM v_transactions
WHERE Flow = 'Savings'
GROUP BY Month
ORDER BY Month;
