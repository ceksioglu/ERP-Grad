-- Sample data: Anadolu Mobilya, a furniture company, from October to December 2026.
-- Rows are found by their business codes, never by generated ids.

-- Posts one stock movement and returns its id.
CREATE FUNCTION pg_temp.move(type TEXT, location TEXT, item TEXT, qty NUMERIC, moved DATE, employee TEXT, why TEXT DEFAULT NULL)
RETURNS INTEGER LANGUAGE sql AS $$
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason)
    SELECT type, l.location_id, i.item_id, qty, moved, e.employee_id, why
    FROM inventory.stock_location l, core.item i, core.employee e
    WHERE l.location_code = location AND i.item_code = item AND e.employee_no = employee
    RETURNING movement_id;
$$;

-- Master data ---------------------------------------------------------------------------

INSERT INTO core.department (department_code, department_name, description, location) VALUES
('URT', 'Üretim',          'Mobilyaların kesim, montaj, zımpara ve boya işlemlerinin yapıldığı birim.', 'Atölye Binası'),
('SAT', 'Satış',           'Müşteri siparişlerinin alınması ve teklif hazırlanması.',                    'İdari Bina'),
('STN', 'Satın Alma',      'Hammadde ve bileşenlerin tedarikçilerden temin edilmesi.',                   'İdari Bina'),
('MUH', 'Muhasebe',        'Fatura, tahsilat, ödeme ve maliyet muhasebesi işlemleri.',                   'İdari Bina'),
('KKT', 'Kalite Kontrol',  'Gelen malzeme ve mamul ürünlerin kalite denetimi.',                          'Atölye Binası'),
('DEP', 'Depo ve Sevkiyat','Hammadde, yarı mamul ve mamul stoklarının yönetimi ve sevkiyat.',            'Depo Binası'),
('YON', 'Yönetim',         'Şirketin genel yönetimi.',                                                    'İdari Bina');

UPDATE core.department SET parent_department_id = (SELECT department_id FROM core.department WHERE department_code = 'YON')
WHERE department_code <> 'YON';

INSERT INTO core.customer (customer_code, customer_name, customer_type, tax_office, tax_number, contact_person, email, phone, address, city, created_on) VALUES
('M-0001', 'Güneş Otel İşletmeleri A.Ş.',      'CORPORATE', 'Muratpaşa',    '1234567890', 'Serkan Arslan',  'satinalma@gunesotel.com.tr',   '0242 311 40 50', 'Lara Caddesi No: 45',            'Antalya',  '2023-02-10'),
('M-0002', 'Boğaziçi Kafe ve Restoran Ltd. Şti.','CORPORATE','Beşiktaş',     '2345678909', 'Elif Koç',       'info@bogazicikafe.com.tr',     '0212 258 61 72', 'Çırağan Caddesi No: 12',         'İstanbul', '2023-05-22'),
('M-0003', 'Ankara Eğitim Kurumları A.Ş.',      'CORPORATE', 'Çankaya',      '3456789014', 'Burak Tunç',     'idari@ankaraegitim.com.tr',    '0312 425 33 18', 'Tunalı Hilmi Caddesi No: 88',    'Ankara',   '2024-01-15'),
('M-0004', 'Ali Veli Kara',                      'INDIVIDUAL', 'Karşıyaka',    '12345678950','Ali Veli Kara',  'aliveli.kara@example.com',     '0541 234 56 78', 'Atatürk Mahallesi 1203. Sokak No: 7','İzmir', '2024-03-04'),
('M-0005', 'Selin Yıldız',                       'INDIVIDUAL', 'Nilüfer',      '23456789060','Selin Yıldız',   'selin.yildiz@example.com',     '0542 345 67 89', 'Özlüce Mahallesi Gül Sokak No: 3','Bursa',   '2024-06-19'),
('M-0006', 'Karadeniz Ofis Çözümleri Ltd. Şti.','CORPORATE', 'Ortahisar',    '4567890128', 'Murat Başaran',  'murat@karadenizofis.com.tr',   '0462 322 90 14', 'Kalkınma Mahallesi Sanayi Sokak No: 21','Trabzon','2024-09-30');

INSERT INTO core.supplier (supplier_code, supplier_name, tax_office, tax_number, contact_person, email, phone, address, city, payment_terms_days) VALUES
('T-0001', 'Kuzey Orman Ürünleri San. ve Tic. A.Ş.', 'Kastamonu',   '5678901233', 'Recep Aksoy',   'satis@kuzeyorman.com.tr',    '0366 214 55 60', 'Organize Sanayi Bölgesi 3. Cadde No: 5', 'Kastamonu', 45),
('T-0002', 'Anadolu Levha ve Kaplama Ltd. Şti.',      'Kayseri',     '6789012346', 'Gül Erdoğan',   'siparis@anadolulevha.com.tr','0352 336 78 90', 'Hacılar Sanayi Sitesi B Blok No: 14',    'Kayseri',  30),
('T-0003', 'Ege Hırdavat ve Bağlantı Elemanları A.Ş.','Bornova',     '7890123451', 'Tolga Karaca',  'tolga@egehirdavat.com.tr',   '0232 462 11 25', 'Işıkkent Sanayi Caddesi No: 62',         'İzmir',    30),
('T-0004', 'Marmara Boya ve Kimya San. Tic. Ltd. Şti.','Gebze',      '8901234565', 'Nur Özkan',     'nur.ozkan@marmaraboya.com.tr','0262 644 20 37','Gebze Organize Sanayi Bölgesi 7. Sokak No: 9','Kocaeli', 60),
('T-0005', 'Bursa Döşemelik Kumaş ve Sünger A.Ş.',    'Osmangazi',   '9012345670', 'Cemal Polat',   'cemal@bursakumas.com.tr',    '0224 261 47 83', 'Merinos Sanayi Bölgesi Tekstil Sokak No: 18','Bursa',   45),
('T-0006', 'Doğu Metal Mobilya Aksesuarları Ltd. Şti.','Ostim',      '0123456789', 'Sibel Yurt',    'sibel@dogumetal.com.tr',     '0312 354 92 06', 'Ostim Sanayi Sitesi 1234. Sokak No: 31', 'Ankara',   30);

INSERT INTO core.item
(item_code, item_name, description, category_code, unit_code,
 is_purchasable, is_manufacturable, is_consumable, is_sellable, is_serialized,
 standard_cost, list_price, reorder_level, lead_time_days) VALUES

('HM-0001', 'Masif Meşe Tahta 30 mm',
 'Kurutulmuş, kalibre edilmiş masif meşe tahta; masa ve sandalye iskeleti üretiminde kullanılır.',
 'RAW_MATERIAL', 'M3', TRUE,  FALSE, TRUE,  FALSE, FALSE, 38500.00, NULL,    5.000, 14),

('HM-0002', 'MDF Levha 18 mm (210x280 cm)',
 'Yüksek yoğunluklu lif levha; dolap gövdesi ve raf yapımında kullanılır.',
 'RAW_MATERIAL', 'PIECE', TRUE, FALSE, TRUE,  TRUE,  FALSE, 1250.00,  1650.00, 20.000, 7),

('BL-0001', 'Çekmece Kulbu - Paslanmaz Çelik 128 mm',
 'Paslanmaz çelik çekmece ve kapak kulbu; montaj sırasında takılır, yedek parça olarak da satılır.',
 'COMPONENT', 'PIECE', TRUE, FALSE, TRUE,  TRUE,  FALSE, 18.50,    35.00,   200.000, 10),

('SM-0001', 'Ahşap Vidası 4x40 mm (200''lü paket)',
 'Çinko kaplama havşa başlı ahşap vidası; montajda tüketilir.',
 'CONSUMABLE', 'PACK', TRUE, FALSE, TRUE, FALSE, FALSE, 95.00, NULL,  50.000, 5),

('SM-0002', 'Su Bazlı Mat Vernik',
 'Mobilya yüzeyleri için çevre dostu, kokusuz, su bazlı mat vernik.',
 'CONSUMABLE', 'LT', TRUE, FALSE, TRUE, FALSE, FALSE, 210.00, NULL,    40.000, 12),

('YM-0001', 'Masif Meşe Masa Ayağı 72 cm',
 'İşlenmiş ve zımparalanmış meşe masa ayağı; masa montajında kullanılır, yedek parça olarak da satılır.',
 'SEMI_FINISHED', 'PIECE', FALSE, TRUE, TRUE, TRUE,  FALSE, 145.00,  290.00,  40.000, 3),

('BL-0002', 'Döşemelik Sandalye Oturağı',
 'Sünger dolgulu, kumaş kaplı sandalye oturağı; bazen dışarıdan hazır alınır, bazen atölyede üretilir.',
 'COMPONENT', 'PIECE', TRUE, TRUE, TRUE,  FALSE, FALSE, 120.00,  NULL,    60.000, 4),

('MM-0001', 'Meşe Yemek Masası 180x90 cm',
 'Masif meşe yemek masası; sipariş üzerine ölçü ve renk seçenekleriyle üretilir.',
 'FINISHED_GOOD', 'PIECE', FALSE, TRUE, FALSE, TRUE, TRUE,  4200.00,  9800.00,  0.000, 21),

('MM-0002', 'Döşemeli Yemek Sandalyesi Model S-100',
 'Meşe iskeletli, kumaş döşemeli yemek sandalyesi.',
 'FINISHED_GOOD', 'PIECE', FALSE, TRUE, FALSE, TRUE, FALSE, 950.00,   2250.00,  0.000, 14),

('MM-0003', 'Çalışma Masası 140x70 cm',
 'MDF gövdeli, 2 çekmeceli ofis çalışma masası.',
 'FINISHED_GOOD', 'PIECE', FALSE, TRUE, FALSE, TRUE, TRUE,  2100.00,  4950.00,  0.000, 10);

INSERT INTO inventory.stock_location (location_code, location_name, location_type) VALUES
('DEPO-ANA',     'Ana Depo (Hammadde ve Mamul)', 'WAREHOUSE'),
('WH-BURSA',     'Bursa Bölge Dağıtım Deposu',   'WAREHOUSE'),
('STORE-IST-01', 'Karaköy Perakende Mağazası',   'STORE'),
('STORE-ANK-01', 'Çankaya Perakende Mağazası',   'STORE'),
('STORE-IZM-01', 'Alsancak Perakende Mağazası',  'STORE');

-- Employees (H2R) -----------------------------------------------------------------------

CREATE TEMP TABLE staff (employee_no, first_name, last_name, job_title, department_code, email, phone, hired_on, salary, supervisor_no) ON COMMIT DROP AS VALUES
('E-0001', 'Mehmet', 'Yılmaz', 'Genel Müdür', 'YON', 'mehmet.yilmaz@anadolumobilya.com.tr', '0532 111 22 33', '2012-03-01', 95000.00, NULL),
('E-0002', 'Ayşe', 'Demir', 'Satış Müdürü', 'SAT', 'ayse.demir@anadolumobilya.com.tr', '0533 222 33 44', '2016-09-15', 62000.00, 'E-0001'),
('E-0003', 'Mustafa', 'Çelik', 'Üretim Şefi', 'URT', 'mustafa.celik@anadolumobilya.com.tr', '0535 333 44 55', '2014-05-20', 58000.00, 'E-0001'),
('E-0004', 'Fatma', 'Şahin', 'Satın Alma Uzmanı', 'STN', 'fatma.sahin@anadolumobilya.com.tr', '0536 444 55 66', '2019-02-11', 45000.00, 'E-0001'),
('E-0005', 'Hasan', 'Öztürk', 'Marangoz Ustası', 'URT', 'hasan.ozturk@anadolumobilya.com.tr', '0537 555 66 77', '2015-11-02', 40000.00, 'E-0003'),
('E-0006', 'Zeynep', 'Kaya', 'Muhasebe Uzmanı', 'MUH', 'zeynep.kaya@anadolumobilya.com.tr', '0538 666 77 88', '2020-06-08', 43000.00, 'E-0001'),
('E-0007', 'İbrahim', 'Aydın', 'Kalite Kontrol Uzmanı', 'KKT', 'ibrahim.aydin@anadolumobilya.com.tr', '0539 777 88 99', '2021-01-18', 41000.00, 'E-0001'),
('E-0008', 'Burcu', 'Kılıç', 'Üretim Planlama Uzmanı', 'URT', 'burcu.kilic@anadolumobilya.com.tr', '0530 888 99 00', '2022-04-04', 47000.00, 'E-0003'),
('E-0009', 'Osman', 'Taş', 'Depo Sorumlusu', 'DEP', 'osman.tas@anadolumobilya.com.tr', '0531 999 00 11', '2018-08-13', 39000.00, 'E-0001');

INSERT INTO core.employee (employee_no, first_name, last_name, email, phone)
SELECT employee_no, first_name, last_name, email, phone FROM staff ORDER BY employee_no;

INSERT INTO hr.employment (employee_id, hired_on)
SELECT employee_id, hired_on::date FROM staff JOIN core.employee USING (employee_no) ORDER BY employee_no;

INSERT INTO hr.position (position_code, position_title)
SELECT 'POS-' || right(employee_no, 2), job_title FROM staff ORDER BY employee_no;

INSERT INTO hr.assignment (employment_id, department_id, position_id, starts_on)
SELECT employment_id, department_id, position_id, staff.hired_on::date
FROM staff JOIN core.employee USING (employee_no) JOIN hr.employment USING (employee_id) JOIN core.department USING (department_code)
JOIN hr.position ON position_title = job_title;

UPDATE hr.assignment a SET supervisor_assignment_id = boss.assignment_id
FROM staff
JOIN core.employee e USING (employee_no) JOIN hr.employment j USING (employee_id)
JOIN core.employee b ON b.employee_no = staff.supervisor_no JOIN hr.employment bj ON bj.employee_id = b.employee_id
JOIN hr.assignment boss ON boss.employment_id = bj.employment_id
WHERE a.employment_id = j.employment_id;

INSERT INTO hr.salary (employment_id, starts_on, monthly_salary)
SELECT employment_id, staff.hired_on::date, salary
FROM staff JOIN core.employee USING (employee_no) JOIN hr.employment USING (employee_id);

-- Opening stock -------------------------------------------------------------------------

SELECT pg_temp.move('ADJUSTMENT_IN', 'DEPO-ANA', item_code, qty, '2026-10-20', 'E-0009', 'Açılış stoğu')
FROM (VALUES ('HM-0001', 2.5), ('HM-0002', 30), ('BL-0001', 120), ('SM-0001', 40), ('SM-0002', 25), ('BL-0002', 5)) AS v(item_code, qty);

-- Customer orders (O2C) -----------------------------------------------------------------

INSERT INTO sales.sales_order (order_no, customer_id, ordered_on, currency_code, status, created_by)
SELECT v.order_no, c.customer_id, v.ordered_on::date, 'TRY', 'CONFIRMED', e.employee_id
FROM (VALUES
 ('SO-2026-0001', 'M-0001', '2026-10-12'),
 ('SO-2026-0002', 'M-0003', '2026-10-20'),
 ('SO-2026-0003', 'M-0004', '2026-10-28'),
 ('SO-2026-0004', 'M-0002', '2026-11-20')
) AS v(order_no, customer_code, ordered_on)
JOIN core.customer c USING (customer_code)
JOIN core.employee e ON e.employee_no = 'E-0002';

INSERT INTO sales.sales_order_line (order_id, line_no, item_id, quantity, unit_price, tax_rate)
SELECT o.order_id, v.line_no, i.item_id, v.qty, i.list_price, 20
FROM (VALUES
 ('SO-2026-0001', 1, 'MM-0002', 40),
 ('SO-2026-0001', 2, 'MM-0001', 10),
 ('SO-2026-0002', 1, 'MM-0003', 25),
 ('SO-2026-0003', 1, 'MM-0001', 1),
 ('SO-2026-0004', 1, 'BL-0001', 20)
) AS v(order_no, line_no, item_code, qty)
JOIN sales.sales_order o USING (order_no)
JOIN core.item i USING (item_code);

-- Recipes and production steps (P2M) ----------------------------------------------------

INSERT INTO engineering.bom (item_id, revision, status, base_quantity, effective_from, approved_by)
SELECT i.item_id, 'A', 'APPROVED', 1, DATE '2026-01-01', e.employee_id
FROM core.item i
CROSS JOIN core.employee e
WHERE i.item_code IN ('MM-0001', 'MM-0002', 'MM-0003', 'YM-0001', 'BL-0002')
  AND e.employee_no = 'E-0003';

INSERT INTO engineering.bom_line (bom_id, line_no, component_item_id, quantity_per, scrap_percent)
SELECT b.bom_id, v.line_no, c.item_id, v.qty, v.scrap
FROM (VALUES
 ('MM-0001', 1, 'YM-0001', 4.0000, 0.00),
 ('MM-0001', 2, 'HM-0001', 0.0600, 8.00),
 ('MM-0001', 3, 'SM-0001', 0.5000, 0.00),
 ('MM-0001', 4, 'SM-0002', 0.8000, 5.00),
 ('MM-0002', 1, 'BL-0002', 1.0000, 0.00),
 ('MM-0002', 2, 'HM-0001', 0.0120, 8.00),
 ('MM-0002', 3, 'SM-0001', 0.2500, 0.00),
 ('MM-0002', 4, 'SM-0002', 0.3000, 5.00),
 ('MM-0003', 1, 'HM-0002', 1.5000, 5.00),
 ('MM-0003', 2, 'BL-0001', 2.0000, 2.00),
 ('MM-0003', 3, 'SM-0001', 0.5000, 0.00),
 ('MM-0003', 4, 'SM-0002', 0.4000, 5.00),
 ('YM-0001', 1, 'HM-0001', 0.0040, 8.00),
 ('YM-0001', 2, 'SM-0002', 0.0500, 5.00),
 ('BL-0002', 1, 'HM-0002', 0.1000, 5.00)
) AS v(parent_code, line_no, comp_code, qty, scrap)
JOIN core.item p        ON p.item_code = v.parent_code
JOIN engineering.bom b    ON b.item_id = p.item_id AND b.revision = 'A'
JOIN core.item c        ON c.item_code = v.comp_code;

INSERT INTO engineering.work_center (work_center_code, work_center_name, department_id, capacity_hours_per_day, hourly_rate)
SELECT v.code, v.name, d.department_id, v.capacity, v.rate
FROM (VALUES
 ('WC-KESIM',   'Kesim Atölyesi',           'URT', 16.00, 600.00),
 ('WC-ZIMPARA', 'Zımpara Hattı',            'URT',  8.00, 350.00),
 ('WC-MONTAJ',  'Montaj Atölyesi',          'URT', 24.00, 450.00),
 ('WC-BOYA',    'Boya ve Vernik Kabini',    'URT',  8.00, 500.00),
 ('WC-KALITE',  'Kalite Kontrol İstasyonu', 'KKT',  8.00, 400.00)
) AS v(code, name, dept_code, capacity, rate)
JOIN core.department d ON d.department_code = v.dept_code;

INSERT INTO engineering.routing (item_id, revision, status)
SELECT i.item_id, 'A', 'APPROVED'
FROM core.item i
WHERE i.item_code IN ('MM-0001', 'MM-0002', 'MM-0003', 'YM-0001', 'BL-0002');

INSERT INTO engineering.routing_operation (routing_id, operation_no, operation_name, work_center_id, setup_minutes, run_minutes_per_unit)
SELECT r.routing_id, v.op_no, v.op_name, w.work_center_id, v.setup, v.run
FROM (VALUES
 ('MM-0001', 10, 'Tahta kesimi',            'WC-KESIM',   30, 45),
 ('MM-0001', 20, 'Zımparalama',             'WC-ZIMPARA', 10, 60),
 ('MM-0001', 30, 'Montaj',                  'WC-MONTAJ',  15, 90),
 ('MM-0001', 40, 'Vernik uygulaması',       'WC-BOYA',    20, 75),
 ('MM-0001', 50, 'Final kalite kontrol',    'WC-KALITE',   5, 15),
 ('MM-0002', 10, 'Parça kesimi',            'WC-KESIM',   30, 20),
 ('MM-0002', 20, 'Zımparalama',             'WC-ZIMPARA', 10, 15),
 ('MM-0002', 30, 'Montaj',                  'WC-MONTAJ',  15, 30),
 ('MM-0002', 40, 'Vernik uygulaması',       'WC-BOYA',    20, 20),
 ('MM-0002', 50, 'Final kalite kontrol',    'WC-KALITE',   5,  5),
 ('MM-0003', 10, 'Levha kesimi',            'WC-KESIM',   30, 40),
 ('MM-0003', 20, 'Montaj',                  'WC-MONTAJ',  15, 60),
 ('MM-0003', 30, 'Final kalite kontrol',    'WC-KALITE',   5, 10),
 ('YM-0001', 10, 'Ayak kesimi ve tornalama','WC-KESIM',   20, 12),
 ('YM-0001', 20, 'Zımparalama',             'WC-ZIMPARA',  5,  6),
 ('BL-0002', 10, 'Taban kesimi',            'WC-KESIM',   10,  3),
 ('BL-0002', 20, 'Döşeme montajı',          'WC-MONTAJ',  10,  8)
) AS v(item_code, op_no, op_name, wc_code, setup, run)
JOIN core.item i                ON i.item_code = v.item_code
JOIN engineering.routing r        ON r.item_id = i.item_id AND r.revision = 'A'
JOIN engineering.work_center w    ON w.work_center_code = v.wc_code;

-- Production plan and its material needs ------------------------------------------------

INSERT INTO planning.production_plan (plan_no, plan_name, period_start, period_end, status, created_by, approved_by, created_at)
SELECT 'PP-2026-11', 'Kasım-Aralık 2026 Üretim Planı', DATE '2026-10-26', DATE '2026-12-18',
       'APPROVED', c.employee_id, a.employee_id, TIMESTAMP '2026-10-23 14:00'
FROM core.employee c, core.employee a
WHERE c.employee_no = 'E-0008' AND a.employee_no = 'E-0003';

-- Line 4 (single table) starts after the legs of line 5 are produced (2026-11-03).
INSERT INTO planning.production_plan_line (production_plan_id, line_no, item_id, sales_order_line_id, planned_quantity, planned_start_date, planned_finish_date)
SELECT pp.production_plan_id, v.line_no, i.item_id, sol.order_line_id, v.qty, v.start_date::date, v.finish_date::date
FROM (VALUES
 (1, 'MM-0002', 'SO-2026-0001', 1,    40, '2026-11-16', '2026-12-04'),
 (2, 'MM-0001', 'SO-2026-0001', 2,    10, '2026-11-09', '2026-12-04'),
 (3, 'MM-0003', 'SO-2026-0002', 1,    25, '2026-11-23', '2026-12-18'),
 (4, 'MM-0001', 'SO-2026-0003', 1,     1, '2026-11-04', '2026-11-10'),
 (5, 'YM-0001', NULL,           NULL, 44, '2026-10-27', '2026-11-03'),   -- dependent demand: legs for 11 tables
 (6, 'BL-0002', NULL,           NULL, 40, '2026-11-04', '2026-11-20')    -- dependent demand: seats for 40 chairs
) AS v(line_no, item_code, so_no, so_line_no, qty, start_date, finish_date)
JOIN planning.production_plan pp ON pp.plan_no = 'PP-2026-11'
JOIN core.item i               ON i.item_code = v.item_code
LEFT JOIN sales.sales_order so       ON so.order_no = v.so_no
LEFT JOIN sales.sales_order_line sol ON sol.order_id = so.order_id AND sol.line_no = v.so_line_no;

INSERT INTO planning.material_requirement (production_plan_line_id, component_item_id, gross_requirement, needed_by_date)
SELECT ppl.production_plan_line_id, bl.component_item_id,
       ROUND(ppl.planned_quantity / b.base_quantity * bl.quantity_per * (1 + bl.scrap_percent / 100), 4),
       ppl.planned_start_date
FROM planning.production_plan pp
JOIN planning.production_plan_line ppl USING (production_plan_id)
JOIN engineering.bom b       ON b.item_id = ppl.item_id AND b.status = 'APPROVED'
                            AND ppl.planned_start_date >= b.effective_from
                            AND (b.effective_to IS NULL OR ppl.planned_start_date <= b.effective_to)
JOIN engineering.bom_line bl ON bl.bom_id = b.bom_id
WHERE pp.plan_no = 'PP-2026-11';

INSERT INTO planning.plan_stock_snapshot (production_plan_id, item_id, on_hand_quantity)
SELECT pp.production_plan_id, comp.component_item_id, COALESCE(SUM(sb.quantity_on_hand), 0)
FROM planning.production_plan pp
JOIN (SELECT DISTINCT line.production_plan_id, req.component_item_id
      FROM planning.material_requirement req
      JOIN planning.production_plan_line line USING (production_plan_line_id)) AS comp USING (production_plan_id)
LEFT JOIN inventory.stock_balance sb ON sb.item_id = comp.component_item_id
WHERE pp.plan_no = 'PP-2026-11'
GROUP BY pp.production_plan_id, comp.component_item_id;

-- Production: 44 table legs, then 1 table. Chair seats are in progress. --------------------

INSERT INTO production.production_order
(order_no, production_plan_line_id, item_id, bom_id, routing_id, planned_quantity,
 planned_start_date, planned_finish_date, responsible_employee_id)
SELECT v.order_no, ppl.production_plan_line_id, ppl.item_id, b.bom_id, r.routing_id, ppl.planned_quantity,
       ppl.planned_start_date, ppl.planned_finish_date, e.employee_id
FROM (VALUES
 ('UE-2026-0001', 5, 'E-0005'),
 ('UE-2026-0002', 4, 'E-0005'),
 ('UE-2026-0003', 6, 'E-0005'),
 ('UE-2026-0004', 1, 'E-0003'),
 ('UE-2026-0005', 2, 'E-0003'),
 ('UE-2026-0006', 3, 'E-0003')
) AS v(order_no, plan_line_no, resp_no)
JOIN planning.production_plan pp       ON pp.plan_no = 'PP-2026-11'
JOIN planning.production_plan_line ppl ON ppl.production_plan_id = pp.production_plan_id AND ppl.line_no = v.plan_line_no
JOIN engineering.bom b                 ON b.item_id = ppl.item_id AND b.revision = 'A'
JOIN engineering.routing r             ON r.item_id = ppl.item_id AND r.revision = 'A'
JOIN core.employee e                 ON e.employee_no = v.resp_no;

-- Rounded up as the API rounds them (MFG-15): to whole units where the unit has no fractions (CORE-6), else to 3
-- decimals. Half a pack of screws per table makes 1 pack for one table, not 0.5.
INSERT INTO production.production_order_component (production_order_id, bom_id, component_item_id, required_quantity)
SELECT po.production_order_id, po.bom_id, bl.component_item_id,
       CASE WHEN u.allows_fractions
            THEN CEIL(po.planned_quantity * bl.quantity_per * (1 + bl.scrap_percent / 100) / b.base_quantity * 1000) / 1000
            ELSE CEIL(po.planned_quantity * bl.quantity_per * (1 + bl.scrap_percent / 100) / b.base_quantity)
       END
FROM production.production_order po
JOIN engineering.bom b             ON b.bom_id = po.bom_id
JOIN engineering.bom_line bl       ON bl.bom_id = b.bom_id
JOIN core.item ci                  ON ci.item_id = bl.component_item_id
JOIN core.unit_of_measure u        ON u.unit_code = ci.unit_code;

UPDATE production.production_order o
SET status = v.status, actual_start_date = v.started::date, actual_finish_date = v.finished::date
FROM (VALUES
 ('UE-2026-0001', 'COMPLETED',   '2026-10-27', '2026-11-03'),
 ('UE-2026-0002', 'COMPLETED',   '2026-11-04', '2026-11-10'),
 ('UE-2026-0003', 'IN_PROGRESS', '2026-11-04', NULL)
) AS v(order_no, status, started, finished)
WHERE o.order_no = v.order_no;

-- Materials are issued before the goods made from them are received.
INSERT INTO production.material_movement (production_order_id, component_item_id, location_id, quantity, movement_id)
SELECT c.production_order_id, c.component_item_id, l.location_id, c.required_quantity,
       pg_temp.move('PROD_ISSUE', l.location_code, i.item_code, c.required_quantity, '2026-10-27', 'E-0009')
FROM production.production_order_component c
JOIN production.production_order o USING (production_order_id)
JOIN core.item i ON i.item_id = c.component_item_id
JOIN inventory.stock_location l ON l.location_code = 'DEPO-ANA'
WHERE o.order_no = 'UE-2026-0001';

INSERT INTO production.production_receipt (production_order_id, item_id, location_id, quantity, movement_id, inspected_by)
SELECT o.production_order_id, o.item_id, l.location_id, o.planned_quantity,
       pg_temp.move('PROD_RECEIPT', l.location_code, i.item_code, o.planned_quantity, '2026-11-03', 'E-0009'), e.employee_id
FROM production.production_order o
JOIN core.item i USING (item_id)
JOIN inventory.stock_location l ON l.location_code = 'DEPO-ANA'
JOIN core.employee e ON e.employee_no = 'E-0007'
WHERE o.order_no = 'UE-2026-0001';

INSERT INTO production.material_movement (production_order_id, component_item_id, location_id, quantity, movement_id)
SELECT c.production_order_id, c.component_item_id, l.location_id, c.required_quantity,
       pg_temp.move('PROD_ISSUE', l.location_code, i.item_code, c.required_quantity, '2026-11-04', 'E-0009')
FROM production.production_order_component c
JOIN production.production_order o USING (production_order_id)
JOIN core.item i ON i.item_id = c.component_item_id
JOIN inventory.stock_location l ON l.location_code = 'DEPO-ANA'
WHERE o.order_no IN ('UE-2026-0002', 'UE-2026-0003');

INSERT INTO production.production_receipt (production_order_id, item_id, location_id, quantity, movement_id, inspected_by)
SELECT o.production_order_id, o.item_id, l.location_id, o.planned_quantity,
       pg_temp.move('PROD_RECEIPT', l.location_code, i.item_code, o.planned_quantity, '2026-11-10', 'E-0009'), e.employee_id
FROM production.production_order o
JOIN core.item i USING (item_id)
JOIN inventory.stock_location l ON l.location_code = 'DEPO-ANA'
JOIN core.employee e ON e.employee_no = 'E-0007'
WHERE o.order_no = 'UE-2026-0002';

INSERT INTO production.production_order_operation
(production_order_id, routing_id, routing_operation_id, planned_setup_minutes, planned_run_minutes, status, operator_id)
SELECT s.production_order_id, s.routing_id, s.routing_operation_id, s.setup_minutes, s.run_minutes, s.op_status,
       CASE WHEN s.op_status <> 'WAITING'
            THEN (SELECT employee_id FROM core.employee WHERE employee_no = 'E-0005') END
FROM (
    SELECT po.production_order_id, po.routing_id, ro.routing_operation_id, ro.setup_minutes,
           ro.run_minutes_per_unit * po.planned_quantity AS run_minutes,
           CASE WHEN po.status = 'COMPLETED'                              THEN 'COMPLETED'
                WHEN po.status = 'IN_PROGRESS' AND ro.operation_no = 10   THEN 'COMPLETED'
                WHEN po.status = 'IN_PROGRESS' AND ro.operation_no = 20   THEN 'IN_PROGRESS'
                ELSE 'WAITING' END AS op_status
    FROM production.production_order po
    JOIN engineering.routing_operation ro ON ro.routing_id = po.routing_id
) s;

-- Purchasing (P2P) ----------------------------------------------------------------------

INSERT INTO purchasing.item_supplier (item_id, supplier_id, unit_price, currency_code, lead_time_days, is_preferred)
SELECT i.item_id, s.supplier_id, v.price, 'TRY', i.lead_time_days, TRUE
FROM (VALUES ('HM-0001', 'T-0001', 38000), ('HM-0002', 'T-0002', 1200), ('BL-0001', 'T-0006', 18),
             ('SM-0001', 'T-0003', 90), ('SM-0002', 'T-0003', 200), ('BL-0002', 'T-0005', 115)) AS v(item_code, supplier_code, price)
JOIN core.item i USING (item_code)
JOIN core.supplier s USING (supplier_code);

-- The last request covers the plan's shortage of chair seats.
INSERT INTO purchasing.purchase_requisition
    (requisition_no, department_id, production_plan_id, requested_by, requested_on, required_by, priority, status, approved_by, notes)
SELECT v.requisition_no, d.department_id, p.production_plan_id, r.employee_id, v.requested_on::date, v.required_by::date, v.priority, 'APPROVED', a.employee_id, v.notes
FROM (VALUES
 ('PR-2026-0001', 'URT', NULL,         'E-0003', '2026-11-01', '2026-11-15', 'HIGH',   'Yemek masası siparişleri için meşe'),
 ('PR-2026-0002', 'DEP', NULL,         'E-0009', '2026-11-03', '2026-11-18', 'MEDIUM', 'Emniyet stoku'),
 ('PR-2026-0003', 'STN', NULL,         'E-0004', '2026-11-05', '2026-11-20', 'MEDIUM', 'Karaköy mağazası yedek parça stoğu'),
 ('PR-2026-0004', 'URT', NULL,         'E-0003', '2026-11-07', '2026-11-22', 'URGENT', 'Montaj ve cila sarf malzemesi'),
 ('PR-2026-0005', 'DEP', 'PP-2026-11', 'E-0009', '2026-11-10', '2026-11-25', 'HIGH',   'Sandalye üretimi için oturak')
) AS v(requisition_no, department_code, plan_no, requester, requested_on, required_by, priority, notes)
JOIN core.department d USING (department_code)
JOIN core.employee r ON r.employee_no = v.requester
JOIN core.employee a ON a.employee_no = 'E-0001'
LEFT JOIN planning.production_plan p USING (plan_no);

INSERT INTO purchasing.purchase_requisition_line (requisition_id, line_no, item_id, quantity, estimated_unit_cost)
SELECT r.requisition_id, v.line_no, i.item_id, v.qty, i.standard_cost
FROM (VALUES
 ('PR-2026-0001', 1, 'HM-0001', 10), ('PR-2026-0002', 1, 'HM-0002', 50), ('PR-2026-0003', 1, 'BL-0001', 500),
 ('PR-2026-0004', 1, 'SM-0001', 100), ('PR-2026-0004', 2, 'SM-0002', 30), ('PR-2026-0005', 1, 'BL-0002', 100)
) AS v(requisition_no, line_no, item_code, qty)
JOIN purchasing.purchase_requisition r USING (requisition_no)
JOIN core.item i USING (item_code);

INSERT INTO purchasing.purchase_order
    (order_no, supplier_id, ordered_on, expected_on, payment_terms_days, currency_code, status, created_by, approved_by)
SELECT v.order_no, s.supplier_id, v.ordered_on::date, v.expected_on::date, s.payment_terms_days, 'TRY', v.status, c.employee_id, a.employee_id
FROM (VALUES
 ('PO-2026-0001', 'T-0001', '2026-11-02', '2026-11-12', 'CLOSED'),
 ('PO-2026-0002', 'T-0002', '2026-11-04', '2026-11-15', 'CLOSED'),
 ('PO-2026-0003', 'T-0006', '2026-11-06', '2026-11-18', 'CLOSED'),
 ('PO-2026-0004', 'T-0003', '2026-11-08', '2026-11-17', 'CLOSED'),
 ('PO-2026-0005', 'T-0005', '2026-11-11', '2026-11-20', 'SENT')
) AS v(order_no, supplier_code, ordered_on, expected_on, status)
JOIN core.supplier s USING (supplier_code)
JOIN core.employee c ON c.employee_no = 'E-0004'
JOIN core.employee a ON a.employee_no = 'E-0001';

-- Each order covers the requisition with the same number, at the supplier's list price.
INSERT INTO purchasing.purchase_order_line (order_id, line_no, requisition_line_id, item_id, quantity, unit_price)
SELECT o.order_id, l.line_no, l.requisition_line_id, l.item_id, l.quantity, p.unit_price
FROM purchasing.purchase_order o
JOIN purchasing.purchase_requisition r ON right(r.requisition_no, 9) = right(o.order_no, 9)
JOIN purchasing.purchase_requisition_line l USING (requisition_id)
JOIN purchasing.item_supplier p ON p.item_id = l.item_id AND p.supplier_id = o.supplier_id;

INSERT INTO purchasing.goods_receipt (receipt_no, order_id, location_id, delivery_note_no, received_on, received_by, inspected_by)
SELECT v.receipt_no, o.order_id, l.location_id, v.note_no, v.received_on::date, r.employee_id, q.employee_id
FROM (VALUES
 ('GR-2026-0001', 'PO-2026-0001', 'DEPO-ANA',     'IRS-KZY-2026-8812', '2026-11-10', 'E-0009'),
 ('GR-2026-0002', 'PO-2026-0002', 'DEPO-ANA',     'IRS-AND-2026-4431', '2026-11-14', 'E-0009'),
 ('GR-2026-0003', 'PO-2026-0003', 'STORE-IST-01', 'IRS-DGU-2026-9022', '2026-11-16', 'E-0002'),
 ('GR-2026-0004', 'PO-2026-0004', 'DEPO-ANA',     'IRS-EGE-2026-1190', '2026-11-15', 'E-0009'),
 ('GR-2026-0005', 'PO-2026-0005', 'WH-BURSA',     'IRS-BRS-2026-5501', '2026-11-18', 'E-0009')
) AS v(receipt_no, order_no, location_code, note_no, received_on, receiver)
JOIN purchasing.purchase_order o USING (order_no)
JOIN inventory.stock_location l USING (location_code)
JOIN core.employee r ON r.employee_no = v.receiver
JOIN core.employee q ON q.employee_no = 'E-0007';

INSERT INTO purchasing.goods_receipt_line
    (receipt_id, line_no, order_id, order_line_id, item_id, location_id, accepted_quantity, rejected_quantity, rejection_reason, movement_id)
SELECT r.receipt_id, ol.line_no, r.order_id, ol.order_line_id, ol.item_id, r.location_id, v.accepted, v.rejected, v.reason,
       pg_temp.move('RECEIPT', l.location_code, v.item_code, v.accepted, r.received_on, e.employee_no)
FROM (VALUES
 ('GR-2026-0001', 'HM-0001', 10, 0, NULL),
 ('GR-2026-0002', 'HM-0002', 48, 2, 'Kenar kırığı'),
 ('GR-2026-0003', 'BL-0001', 500, 0, NULL),
 ('GR-2026-0004', 'SM-0001', 100, 0, NULL),
 ('GR-2026-0004', 'SM-0002', 30, 0, NULL),
 ('GR-2026-0005', 'BL-0002', 58, 2, 'Dikiş söküğü ve leke')
) AS v(receipt_no, item_code, accepted, rejected, reason)
JOIN purchasing.goods_receipt r USING (receipt_no)
JOIN core.item i USING (item_code)
JOIN purchasing.purchase_order_line ol ON ol.order_id = r.order_id AND ol.item_id = i.item_id
JOIN inventory.stock_location l ON l.location_id = r.location_id
JOIN core.employee e ON e.employee_id = r.received_by;

INSERT INTO purchasing.supplier_invoice
    (invoice_no, order_id, supplier_id, currency_code, issued_on, due_on, subtotal_amount, tax_amount, status, recorded_by, approved_by)
SELECT v.invoice_no, o.order_id, o.supplier_id, o.currency_code, v.issued_on::date, v.issued_on::date + o.payment_terms_days,
       v.subtotal, v.tax, 'APPROVED', r.employee_id, a.employee_id
FROM (VALUES
 ('FAT-KZY-2026-0101', 'PO-2026-0001', '2026-11-11', 380000, 76000),
 ('FAT-AND-2026-0201', 'PO-2026-0002', '2026-11-15', 57600, 11520),
 ('FAT-DGU-2026-0301', 'PO-2026-0003', '2026-11-17', 9000, 1800),
 ('FAT-EGE-2026-0401', 'PO-2026-0004', '2026-11-16', 15000, 3000),
 ('FAT-BRS-2026-0501', 'PO-2026-0005', '2026-11-19', 6670, 1334)
) AS v(invoice_no, order_no, issued_on, subtotal, tax)
JOIN purchasing.purchase_order o USING (order_no)
JOIN core.employee r ON r.employee_no = 'E-0006'
JOIN core.employee a ON a.employee_no = 'E-0001';

-- Suppliers bill only the accepted goods.
INSERT INTO purchasing.supplier_invoice_line (invoice_id, line_no, order_id, receipt_line_id, item_id, quantity, unit_price, tax_rate)
SELECT i.invoice_id, r.line_no, i.order_id, r.receipt_line_id, r.item_id, r.accepted_quantity, o.unit_price, 20
FROM purchasing.supplier_invoice i
JOIN purchasing.goods_receipt_line r USING (order_id)
JOIN purchasing.purchase_order_line o USING (order_line_id);

-- The third invoice is partly paid and the fifth is unpaid.
INSERT INTO purchasing.supplier_payment (payment_no, supplier_id, paid_on, payment_method, bank_reference, currency_code, amount, recorded_by)
SELECT v.payment_no, s.supplier_id, v.paid_on::date, v.method, v.reference, 'TRY', v.amount, e.employee_id
FROM (VALUES
 ('PAY-2026-0001', 'T-0001', '2026-12-03', 'EFT',           'TR-ISBK-20261203-9941',  456000),
 ('PAY-2026-0002', 'T-0002', '2026-12-02', 'BANK_TRANSFER', 'TR-GARN-20261202-4412',  69120),
 ('PAY-2026-0003', 'T-0006', '2026-11-25', 'CREDIT_CARD',   'POS-YKBNK-20261125-881', 5000),
 ('PAY-2026-0004', 'T-0003', '2026-12-01', 'BANK_TRANSFER', 'TR-AKBK-20261201-1209',  18000)
) AS v(payment_no, supplier_code, paid_on, method, reference, amount)
JOIN core.supplier s USING (supplier_code)
JOIN core.employee e ON e.employee_no = 'E-0006';

INSERT INTO purchasing.supplier_payment_allocation (payment_id, invoice_id, supplier_id, currency_code, amount)
SELECT p.payment_id, i.invoice_id, p.supplier_id, p.currency_code, p.amount
FROM purchasing.supplier_payment p
JOIN purchasing.supplier_invoice i USING (supplier_id);

-- Move chair seats to the main warehouse, where they are used.
INSERT INTO inventory.stock_transfer (item_id, quantity, from_location_id, to_location_id, out_movement_id, in_movement_id)
SELECT i.item_id, 40, f.location_id, t.location_id,
       pg_temp.move('TRANSFER_OUT', 'WH-BURSA', 'BL-0002', 40, '2026-11-20', 'E-0009'),
       pg_temp.move('TRANSFER_IN', 'DEPO-ANA', 'BL-0002', 40, '2026-11-20', 'E-0009')
FROM core.item i, inventory.stock_location f, inventory.stock_location t
WHERE i.item_code = 'BL-0002' AND f.location_code = 'WH-BURSA' AND t.location_code = 'DEPO-ANA';

-- Shipping, invoicing and payment (O2C) -------------------------------------------------

-- The table that was just made, and 20 handles from the Karaköy store.
INSERT INTO sales.shipment (order_line_id, item_id, location_id, quantity, movement_id)
SELECT ol.order_line_id, ol.item_id, l.location_id, ol.quantity,
       pg_temp.move('SALE_ISSUE', l.location_code, i.item_code, ol.quantity, v.shipped_on::date, v.shipper)
FROM (VALUES ('SO-2026-0003', 'DEPO-ANA', '2026-11-12', 'E-0009'), ('SO-2026-0004', 'STORE-IST-01', '2026-11-20', 'E-0002'))
     AS v(order_no, location_code, shipped_on, shipper)
JOIN sales.sales_order o USING (order_no)
JOIN sales.sales_order_line ol USING (order_id)
JOIN core.item i USING (item_id)
JOIN inventory.stock_location l USING (location_code);

INSERT INTO production.item_unit (item_id, production_order_id, production_receipt_id, serial_number, status, shipment_id)
SELECT o.item_id, o.production_order_id, r.production_receipt_id, 'MM1-2026-000001', 'SHIPPED', s.shipment_id
FROM production.production_order o
JOIN production.production_receipt r USING (production_order_id)
JOIN sales.shipment s ON s.item_id = o.item_id
WHERE o.order_no = 'UE-2026-0002';

INSERT INTO sales.customer_invoice (invoice_no, order_id, issued_on, due_on, subtotal_amount, tax_amount, issued_by)
SELECT v.invoice_no, o.order_id, v.issued_on::date, v.due_on::date, v.subtotal, v.tax, e.employee_id
FROM (VALUES
 ('INV-2026-0001', 'SO-2026-0003', '2026-11-12', '2026-12-12', 9800, 1960),
 ('INV-2026-0002', 'SO-2026-0004', '2026-11-20', '2026-12-20', 700, 140)
) AS v(invoice_no, order_no, issued_on, due_on, subtotal, tax)
JOIN sales.sales_order o USING (order_no)
JOIN core.employee e ON e.employee_no = 'E-0006';

INSERT INTO sales.customer_invoice_line (invoice_id, line_no, order_id, order_line_id, item_id, quantity, unit_price, tax_rate)
SELECT i.invoice_id, l.line_no, l.order_id, l.order_line_id, l.item_id, l.quantity, l.unit_price, l.tax_rate
FROM sales.customer_invoice i
JOIN sales.sales_order_line l USING (order_id);

-- Two handles are returned, credited and refunded.
INSERT INTO sales.credit_note (credit_note_no, invoice_id, order_id, issued_on, reason, subtotal_amount, tax_amount, issued_by)
SELECT 'CN-2026-0001', i.invoice_id, i.order_id, '2026-11-25', 'Müşteri iadesi', 70, 14, i.issued_by
FROM sales.customer_invoice i WHERE i.invoice_no = 'INV-2026-0002';

INSERT INTO sales.sales_return (credit_note_id, order_id, order_line_id, item_id, location_id, quantity, movement_id)
SELECT c.credit_note_id, c.order_id, s.order_line_id, s.item_id, s.location_id, 2,
       pg_temp.move('SALE_RETURN', 'STORE-IST-01', 'BL-0001', 2, '2026-11-25', 'E-0002')
FROM sales.credit_note c
JOIN sales.sales_order_line ol USING (order_id)
JOIN sales.shipment s USING (order_line_id);

INSERT INTO sales.customer_payment (payment_no, invoice_id, payment_type, paid_on, amount, recorded_by)
SELECT v.payment_no, i.invoice_id, v.type, v.paid_on::date, v.amount, i.issued_by
FROM (VALUES
 ('RCV-2026-0001', 'INV-2026-0001', 'PAYMENT', '2026-11-20', 11760),
 ('RCV-2026-0002', 'INV-2026-0002', 'PAYMENT', '2026-11-21', 840),
 ('REF-2026-0001', 'INV-2026-0002', 'REFUND',  '2026-11-26', 84)
) AS v(payment_no, invoice_no, type, paid_on, amount)
JOIN sales.customer_invoice i USING (invoice_no);

-- Running totals ------------------------------------------------------------------------

UPDATE sales.sales_order_line l SET
    planned_quantity  = (SELECT COALESCE(SUM(planned_quantity), 0) FROM planning.production_plan_line WHERE sales_order_line_id = l.order_line_id),
    shipped_quantity  = (SELECT COALESCE(SUM(quantity), 0) FROM sales.shipment WHERE order_line_id = l.order_line_id),
    returned_quantity = (SELECT COALESCE(SUM(quantity), 0) FROM sales.sales_return WHERE order_line_id = l.order_line_id),
    invoiced_quantity = (SELECT COALESCE(SUM(quantity), 0) FROM sales.customer_invoice_line WHERE order_line_id = l.order_line_id);

UPDATE sales.customer_invoice i SET
    paid_amount     = (SELECT COALESCE(SUM(amount), 0) FROM sales.customer_payment WHERE invoice_id = i.invoice_id AND payment_type = 'PAYMENT'),
    credited_amount = (SELECT COALESCE(SUM(subtotal_amount + tax_amount), 0) FROM sales.credit_note WHERE invoice_id = i.invoice_id),
    refunded_amount = (SELECT COALESCE(SUM(amount), 0) FROM sales.customer_payment WHERE invoice_id = i.invoice_id AND payment_type = 'REFUND');

UPDATE production.production_order o SET
    received_quantity = (SELECT COALESCE(SUM(quantity), 0) FROM production.production_receipt WHERE production_order_id = o.production_order_id);

-- MFG-10: a completed order takes up its plan line at what it received, a cancelled one not at all.
UPDATE planning.production_plan_line l SET
    assigned_quantity = (SELECT COALESCE(SUM(CASE WHEN status = 'COMPLETED' THEN received_quantity ELSE planned_quantity END), 0)
                         FROM production.production_order
                         WHERE production_plan_line_id = l.production_plan_line_id AND status <> 'CANCELLED');

UPDATE production.production_order_component c SET
    issued_quantity = (SELECT COALESCE(SUM(quantity), 0) FROM production.material_movement
                       WHERE production_order_id = c.production_order_id AND component_item_id = c.component_item_id);

UPDATE purchasing.purchase_order_line l SET
    received_quantity = (SELECT COALESCE(SUM(accepted_quantity), 0) FROM purchasing.goods_receipt_line WHERE order_line_id = l.order_line_id);

UPDATE purchasing.goods_receipt_line l SET
    billed_quantity = (SELECT COALESCE(SUM(quantity), 0) FROM purchasing.supplier_invoice_line WHERE receipt_line_id = l.receipt_line_id);

UPDATE purchasing.supplier_payment p SET
    allocated_amount = (SELECT COALESCE(SUM(amount), 0) FROM purchasing.supplier_payment_allocation WHERE payment_id = p.payment_id);

UPDATE purchasing.supplier_invoice i SET
    paid_amount = (SELECT COALESCE(SUM(amount), 0) FROM purchasing.supplier_payment_allocation WHERE invoice_id = i.invoice_id);
