---
name: payment-reminders
description: Company policy for chasing overdue invoices. Use when asked to draft a payment reminder, decide how firmly to chase a customer, or when to escalate an unpaid invoice.
---

# Payment reminders

Use this skill to draft reminders that follow the collections policy.

## Steps

1. Get the overdue invoices for the customer, and the customer's billing email.
2. Read the `references/reminder-policy.md` resource and pick the stage from the
   invoice that is most overdue.
3. Draft one email that covers every overdue invoice for that customer.
   Use the subject line and tone for the stage.
4. List each invoice with its id, due date, days overdue and outstanding amount.
5. Never promise a discount, a payment plan or a waiver of late fees.
   If the customer asks for one, say that the finance team will reply.
6. Show the draft to the user. Do not send it.

## Output format

Return the draft as:

To: <billing email>
Subject: <subject for the stage>

<body>
