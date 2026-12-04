-- Every savings movement, so an unexpected monthly amount can be traced
SELECT
	Date                        AS "Date",
	Time                        AS "Time",
	Account                     AS "Account",
	Category                    AS "Category",
	Merchant                    AS "Merchant",
	round(Amount, 2)            AS "Amount",
	substr(Note, 1, 60)         AS "Note"
FROM v_transactions
WHERE Flow = 'Savings'
ORDER BY Date, Time;
