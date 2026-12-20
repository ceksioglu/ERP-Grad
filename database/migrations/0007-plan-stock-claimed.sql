-- Planning counts stock once in total, not once per plan (P-4): each plan's stock is what's on hand, less what other
-- approved plans and unfinished production orders still need of it and haven't been issued. Approval keeps that claim
-- next to the stock on hand, so the plan shows why it had less to plan with.
ALTER TABLE planning.plan_stock_snapshot
    ADD COLUMN claimed_quantity NUMERIC(15,4) NOT NULL DEFAULT 0 CHECK (claimed_quantity >= 0 AND claimed_quantity <> 'NaN');
