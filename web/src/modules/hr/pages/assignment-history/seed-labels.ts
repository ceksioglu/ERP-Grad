// Presentation-only translations for exact names in the synthetic seed dataset.
// Match both stable business code and original seed label; unknown or renamed data stays unchanged.
const labels = {
  department: new Map<string, readonly [string, string]>([
    ['URT', ['Üretim', 'Manufacturing']],
    ['SAT', ['Satış', 'Sales']],
    ['STN', ['Satın Alma', 'Purchasing']],
    ['MUH', ['Muhasebe', 'Accounting']],
    ['KKT', ['Kalite Kontrol', 'Quality Control']],
    ['DEP', ['Depo ve Sevkiyat', 'Warehouse & Dispatch']],
    ['YON', ['Yönetim', 'Management']],
  ]),
  position: new Map<string, readonly [string, string]>([
    ['POS-01', ['Genel Müdür', 'General Manager']],
    ['POS-02', ['Satış Müdürü', 'Sales Manager']],
    ['POS-03', ['Üretim Şefi', 'Production Supervisor']],
    ['POS-04', ['Satın Alma Uzmanı', 'Purchasing Specialist']],
    ['POS-05', ['Marangoz Ustası', 'Master Carpenter']],
    ['POS-06', ['Muhasebe Uzmanı', 'Accounting Specialist']],
    ['POS-07', ['Kalite Kontrol Uzmanı', 'Quality Control Specialist']],
    ['POS-08', ['Üretim Planlama Uzmanı', 'Production Planning Specialist']],
    ['POS-09', ['Depo Sorumlusu', 'Warehouse Supervisor']],
  ]),
};

export function assignmentLabel(kind: keyof typeof labels, code: string, value: string, language: string): string {
  const entry = labels[kind].get(code);
  return language === 'en' && entry?.[0] === value ? (entry[1] ?? value) : value;
}
