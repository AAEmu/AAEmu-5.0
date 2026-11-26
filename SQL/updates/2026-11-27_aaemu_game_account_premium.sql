-- Account premium attribute (Patron / Меценат), granted by AccountAttributeEffect (kind_id = 2)
-- when using items like 42157 "생활의 아키: 실속형 30일" (use_skill 34969 -> effect 60182 -> account_attribute_effects 13).
-- kind_value: 0 = none, 1 = Patrician, 3 = Patron; times are UTC.

ALTER TABLE `accounts`
	ADD COLUMN `premium_kind` INT UNSIGNED NOT NULL DEFAULT 0 COMMENT 'Account attribute kind_value: 0=none, 1=Patrician, 3=Patron' AFTER `last_loyalty_tick`,
	ADD COLUMN `premium_start` DATETIME NOT NULL DEFAULT '1970-01-01 00:00:00' COMMENT 'Account attribute start time (UTC)' AFTER `premium_kind`,
	ADD COLUMN `premium_end` DATETIME NOT NULL DEFAULT '1970-01-01 00:00:00' COMMENT 'Account attribute end time (UTC)' AFTER `premium_start`;
