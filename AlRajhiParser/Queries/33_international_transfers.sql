-- International transfers per month: what was sent abroad and what it cost
--
-- Everything filed under the 'تحويلات خارجية' group is counted, so the transfer itself and its fee
-- land in the same month. 'Fees' is a separate column because a fee is a real cost and a transfer is
-- money that left the country.

SELECT
	Month                                                        AS "Month",
	SUM(CategoryGroup = 'تحويلات خارجية' AND Debit > 0)           AS "OutRows",
	round(SUM(CASE WHEN Flow = 'Transfer' THEN Debit END), 2)     AS "Sent",
	round(SUM(CASE WHEN Flow = 'Fee' THEN Debit END), 2)          AS "Fees",
	round(SUM(CASE WHEN Flow = 'Transfer' THEN Credit END), 2)    AS "Received",
	round(SUM(Debit), 2)                                          AS "Total"
FROM v_transactions
WHERE CategoryGroup = 'تحويلات خارجية'
GROUP BY Month
ORDER BY Month;
