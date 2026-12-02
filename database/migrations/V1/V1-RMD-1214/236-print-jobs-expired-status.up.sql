-- Adds the Expired status for print jobs whose kitchen ticket is older than the print window.
-- An expired job is terminal and is never sent to a printer.
ALTER TABLE kitchen.print_jobs
    DROP CONSTRAINT print_jobs_status_check;

ALTER TABLE kitchen.print_jobs
    ADD CONSTRAINT print_jobs_status_check
    CHECK (status IN ('Pending', 'Leased', 'Printing', 'Printed', 'Failed', 'DeadLetter', 'Cancelled', 'AwaitingOperatorReview', 'Expired'));
