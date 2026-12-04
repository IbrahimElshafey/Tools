-- Card and internet purchases that only the payment channel named, biggest merchant first
--
-- These rows are already counted as spending - they sit in the 'مشتريات' group - but the category
-- says nothing about what was bought. Every line that repeats is a rule worth adding to
-- appsettings.json: put the merchant fragment in the 'Pattern' of the matching rule, run
-- --recategorize, and the amount moves out of this list and into a real category.

SELECT
	Category                                AS "Category",
	Merchant                                AS "Merchant",
	COUNT(*)                                AS "Count",
	round(SUM(Debit), 2)                    AS "Out",
	round(SUM(Debit) / COUNT(*), 2)         AS "Average",
	MIN(Date)                               AS "First",
	MAX(Date)                               AS "Last"
FROM v_expenses
WHERE Category IN ('مشتريات نقاط البيع', 'مشتريات إنترنت')
GROUP BY Category, Merchant
ORDER BY SUM(Debit) DESC
LIMIT 80;
