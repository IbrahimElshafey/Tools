-- Reconciliation: does the stored history add up to the balances the statement printed?
--
-- The opening balance is the earliest row's balance minus its amount, the closing balance is the
-- latest row's balance. 'Gap' is what the movements add up to minus what the balances moved by; a
-- non-zero value means a statement is missing from the database or a row was skipped while parsing.
-- The rows are ordered by date and time rather than by balance, because a balance goes up and down
-- and neither its minimum nor its maximum is the opening or the closing figure.

WITH numbered AS (
	SELECT
		Account,
		Amount,
		Balance,
		ROW_NUMBER() OVER (PARTITION BY Account ORDER BY Date, Time, Id)                 AS First,
		ROW_NUMBER() OVER (PARTITION BY Account ORDER BY Date DESC, Time DESC, Id DESC)  AS Last
	FROM v_transactions
),
opening AS (
	SELECT Account, round(Balance - Amount, 2) AS Opening FROM numbered WHERE First = 1
),
closing AS (
	SELECT Account, round(Balance, 2) AS Closing FROM numbered WHERE Last = 1
),
totals AS (
	SELECT
		Account,
		COUNT(*)              AS Rows,
		MIN(Date)             AS FromDate,
		MAX(Date)             AS ToDate,
		round(SUM(Amount), 2) AS Movements
	FROM v_transactions
	GROUP BY Account
)

SELECT
	t.Account                                        AS "Account",
	t.Rows                                           AS "Rows",
	t.FromDate                                       AS "From",
	t.ToDate                                         AS "To",
	o.Opening                                        AS "Opening",
	c.Closing                                        AS "Closing",
	t.Movements                                      AS "Movements",
	round(c.Closing - o.Opening, 2)                  AS "BalanceMoved",
	round(t.Movements - (c.Closing - o.Opening), 2)  AS "Gap"
FROM totals t
JOIN opening o USING (Account)
JOIN closing c USING (Account)
ORDER BY t.Account;
