ALTER TABLE media ADD COLUMN valid_from INTEGER CHECK (valid_from BETWEEN 0 AND 3652058);
ALTER TABLE media ADD COLUMN valid_to INTEGER
    CHECK (valid_to BETWEEN 0 AND 3652058)
    CHECK (valid_from IS NULL OR valid_to IS NULL OR valid_from <= valid_to);
