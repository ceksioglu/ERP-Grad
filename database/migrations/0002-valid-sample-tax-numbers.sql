-- The sample customers' and suppliers' tax numbers now pass the VKN and TC kimlik checks the backend makes.
-- database/seed/sample-data.sql has the new numbers; this fixes databases that loaded the old ones.
-- Only rows that still hold the old sample number change, so real data is never touched.
UPDATE core.customer SET tax_number = '2345678909' WHERE customer_code = 'M-0002' AND tax_number = '2345678901';
UPDATE core.customer SET tax_number = '3456789014' WHERE customer_code = 'M-0003' AND tax_number = '3456789012';
UPDATE core.customer SET tax_number = '12345678950' WHERE customer_code = 'M-0004' AND tax_number = '12345678901';
UPDATE core.customer SET tax_number = '23456789060' WHERE customer_code = 'M-0005' AND tax_number = '23456789012';
UPDATE core.customer SET tax_number = '4567890128' WHERE customer_code = 'M-0006' AND tax_number = '4567890123';
UPDATE core.supplier SET tax_number = '5678901233' WHERE supplier_code = 'T-0001' AND tax_number = '5678901234';
UPDATE core.supplier SET tax_number = '6789012346' WHERE supplier_code = 'T-0002' AND tax_number = '6789012345';
UPDATE core.supplier SET tax_number = '7890123451' WHERE supplier_code = 'T-0003' AND tax_number = '7890123456';
UPDATE core.supplier SET tax_number = '8901234565' WHERE supplier_code = 'T-0004' AND tax_number = '8901234567';
UPDATE core.supplier SET tax_number = '9012345670' WHERE supplier_code = 'T-0005' AND tax_number = '9012345678';
