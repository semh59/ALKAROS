-- Migration 237 down: drop the menu counter sales of order lines without a default location.
DROP TABLE IF EXISTS menu.daily_menu_counter_sales;
