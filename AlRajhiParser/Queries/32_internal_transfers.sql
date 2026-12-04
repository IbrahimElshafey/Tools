-- Transfers between the holder's own accounts, per month
--
-- These are not spending: the money never left. A month nets to zero when both sides of the move are
-- in the database; a non-zero net means one account is missing from it, which is worth knowing before
-- reading any of the other reports.

SELECT
	Month                                                    AS "Month",
	SUM(Debit > 0)                                           AS "OutRows",
	round(SUM(Debit), 2)                                     AS "Out",
	SUM(Credit > 0)                                          AS "InRows",
	round(SUM(Credit), 2)                                    AS "In",
	round(SUM(Amount), 2)                                    AS "Net"
FROM v_transactions
WHERE Flow = 'Transfer' AND Category = 'تحويلات داخلية'
GROUP BY Month
ORDER BY Month;
