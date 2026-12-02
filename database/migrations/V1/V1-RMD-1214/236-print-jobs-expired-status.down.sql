-- Expired jobs cannot exist under the previous constraint; they become Cancelled, which is the closest terminal state.
UPDATE kitchen.print_jobs
SET status = 'Cancelled'
WHERE status = 'Expired';

ALTER TABLE kitchen.print_jobs
    DROP CONSTRAINT IF EXISTS print_jobs_status_check;

ALTER TABLE kitchen.print_jobs
    ADD CONSTRAINT print_jobs_status_check
    CHECK (status IN ('Pending', 'Leased', 'Printing', 'Printed', 'Failed', 'DeadLetter', 'Cancelled', 'AwaitingOperatorReview'));
