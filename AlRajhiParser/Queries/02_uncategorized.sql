-- Uncategorized rows by merchant, biggest first: the work list for the rules
--
-- Every line is a rule that is missing from appsettings.json. Add the merchant fragment to a rule's
-- 'Pattern' (or create one), run --recategorize and this list gets shorter.

SELECT
	Category                                AS "Category",
	Merchant                                AS "Merchant",
	COUNT(*)                                AS "Count",
	round(SUM(Amount), 2)                   AS "Total",
	round(SUM(Debit), 2)                    AS "Out",
	round(SUM(Credit), 2)                   AS "In",
	MIN(Date)                               AS "First",
	MAX(Date)                               AS "Last",
	substr(MIN(Type), 1, 40)                AS "SampleType"
FROM v_uncategorized
GROUP BY Category, Merchant
ORDER BY abs(SUM(Amount)) DESC
LIMIT 80;
