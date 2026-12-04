-- Views shared by the reporting queries (run before them, never printed)
--
-- One row of Transactions is one movement of money. Amount is signed: negative left the account,
-- positive came in. Debit and Credit below split it into the two positive columns a statement shows,
-- so a query can sum either side without a CASE of its own.
--
-- Category       what the money was for ('PAKISTAN REMITTANCE', 'PANDA', 'SALARY')
-- CategoryGroup  the bucket opposite categories share, so a payment and its refund net out
-- Flow           Expense, Income, Transfer, Savings, Refund, Fee, Cash or Uncategorized
-- Merchant       the merchant name taken out of the note
--
-- Flow = 'Uncategorized' means no rule named the row: it is either a fallback or a category that only
-- names the payment channel, and the reports leave it out of the spending totals instead of
-- pretending it is a category.

DROP VIEW IF EXISTS v_transactions;

CREATE VIEW v_transactions AS
SELECT
	Id,
	Account,
	Date,
	substr(Date, 1, 7)                                    AS Month,
	substr(Date, 1, 4)                                    AS Year,
	Time,
	Type,
	Note,
	Description,
	Amount,
	Balance,
	Category,
	CategoryGroup,
	Flow,
	Merchant,
	CASE WHEN Amount < 0 THEN -Amount ELSE 0 END          AS Debit,
	CASE WHEN Amount > 0 THEN Amount ELSE 0 END           AS Credit
FROM Transactions;

-- The rows that are real spending: money out that a rule named.
DROP VIEW IF EXISTS v_expenses;

CREATE VIEW v_expenses AS
SELECT *
FROM v_transactions
WHERE Flow = 'Expense' AND Debit > 0;

-- The rows that are real income: money in that a rule named.
DROP VIEW IF EXISTS v_income;

CREATE VIEW v_income AS
SELECT *
FROM v_transactions
WHERE Flow = 'Income' AND Credit > 0;

-- Everything still waiting for a rule.
DROP VIEW IF EXISTS v_uncategorized;

CREATE VIEW v_uncategorized AS
SELECT *
FROM v_transactions
WHERE Flow = 'Uncategorized';
