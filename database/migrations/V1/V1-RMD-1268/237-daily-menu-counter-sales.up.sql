-- Migration 237: daily menu counter sales of order lines whose stock item has no default location.
-- Such a line has no portion reservation, so the counter records it here instead.
CREATE TABLE IF NOT EXISTS menu.daily_menu_counter_sales (
    order_item_id UUID PRIMARY KEY,
    daily_menu_item_id UUID NOT NULL REFERENCES menu.daily_menu_items(daily_menu_item_id) ON DELETE CASCADE,
    portion_count NUMERIC(14, 4) NOT NULL CHECK (portion_count > 0),
    returned_portions NUMERIC(14, 4) NOT NULL DEFAULT 0 CHECK (returned_portions >= 0),
    wasted_portions NUMERIC(14, 4) NOT NULL DEFAULT 0 CHECK (wasted_portions >= 0),
    occurred_at TIMESTAMPTZ NOT NULL,
    CONSTRAINT ck_daily_menu_counter_sales_split CHECK (returned_portions + wasted_portions <= portion_count)
);

CREATE INDEX IF NOT EXISTS idx_daily_menu_counter_sales_item
    ON menu.daily_menu_counter_sales (daily_menu_item_id);
