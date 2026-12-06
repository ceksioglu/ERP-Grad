# H2R: PR #5 kabul ölçütleri ve tez notu

Kapsam: Mehmet Murat Albayrakoğlu'nun 3 Aralık 2026 tarihli H2R tasarımı ile ERP-Grad'deki atama/transfer/işten ayrılma akışının birleşimi. Aşağıdaki teknik inceleme, hocanın onayı veya PR inceleyicisinin kararı değildir.

## PR kabul ölçütleri

1. **Pozisyon ve yönetici ilişkisi doğru kuruluyor.** Bir çalışanın ataması, departman ve pozisyon kataloğuna geçerli referanslarla bağlanır. Yönetici seçilirse referans, kişinin kendisine değil, başka bir çalışanın yeni atamanın başlangıç gününü kapsayan atamasına gider. Yöneticisiz atama mümkündür. Yöneticiye sonradan transfer yapıldığında eski kayıt, o tarihte bağlandığı yönetici atamasını korur; kendiliğinden yeni kayda yönlenmez. Hocanın kavramsal modeli korunur, ancak kaynak SQL aynen kopyalanmadı: ortak çalışan/departman kimlikleri korunuyor ve ERP görünümü hocanın sütun adlarını sunuyor.
2. **Transfer geçmişi kaybetmiyor veya tarihleri çakıştırmıyor.** Çalışan yeni departmana D tarihinde geçtiğinde önceki atamanın satır kimliği, başlangıç tarihi, eski pozisyon/departman/yönetici bilgisi korunur; yalnızca bitişi işlenir. Eski satırın son geçerli günü kullanıcı görünümünde D−1, yeni atamanın başlangıcı D'dir. Operasyonel tabloda eski atamanın hariç bitiş sınırı D olarak saklanır. Transferden sonra tam bir açık atama kalır; eskiyle aynı veya daha erken başlangıçla transfer kabul edilmez. Ayrılış yeni işlemleri engeller, geçmiş atama ve satış referansı korunur.

## Doğrulama kaydı

Yerel PostgreSQL 18'de boş ve geçici veritabanı kullanıldı. Sıra: `db_init.sql`, `o2c-database.sql`, `h2r-prototype.sql`, `h2r-faculty-extension.sql`, `h2r-o2c-policy.sql`, sonra aşağıdaki üç test. Hepsi `ON_ERROR_STOP=1` ile başarılı; test işlemleri geri alındı, geçici kayıtlar kalmadı.

| Test | Doğrulanan davranış |
|---|---|
| `h2r-faculty-tests.sql` | Pozisyon, geçmişe bağlı yönetici ataması ve üst departman ilişkisi doğru okunuyor. Olmayan pozisyon/yönetici, kendi kendine yönetici/üst departman ve ikinci açık atama engelleniyor. Transferde eski kayıt ve dahil son gün D−1 doğrulanıyor. İzinli durum atamayı koruyor, emeklilik açık atamayı kapatıyor ve işe girişten önce bitiş reddediliyor. |
| `h2r-tests.sql` | İlk atama, aynı güne transfer reddi, sonraki güne başarılı transfer, eski satırın hariç bitiş sınırı D, ayrılış sonrası yeniden atama reddi. |
| `h2r-o2c-integration-test.sql` | Ayrılıştan önce oluşturulan satış emri eski çalışan kimliğine bağlı kalıyor; ayrılmış çalışan için yeni satış emri engelleniyor. |

**Kapsam sınırı:** Başlangıç tarihini kapsayan yönetici kontrolü ve tarih çakışması denetimi servis fonksiyonu `hr.assign_position` üzerinden uygulanır. UI da bu fonksiyonu çağırmalıdır; doğrudan tablo yazımının aynı kontrolleri tamamen uyguladığı iddia edilmemelidir. Çok seviyeli hiyerarşi döngülerini engelleme, yönetici değişikliğinde bağlı atamaları otomatik taşıma, bordro, oturum ve yetkiler bu sürümün dışında. Bunlar, modelin hocanın örneğiyle kavramsal uyumunu bozmaz ama üretime hazırlık kapsamına girer.

## Tez için katkı paragrafı

> H2R modülündeki katkım, işe atama, bölüm değişikliği ve işten ayrılma akışlarını ortak ERP çalışan kimliği üzerinden, tarihsel izlenebilirliği koruyacak biçimde tasarlamak ve doğrulamaktı. Danışmanımızın pozisyon kataloğu, departman hiyerarşisi ve yönetici ataması modelini, mevcut çalışan ve departman tablolarını değiştirmeden yeni bir kimlik düzenine geçmeye gerek kalmayacak şekilde projeye uyarladık. Transfer sırasında önceki atamayı silmek yerine tarih aralığını kapatıp yeni kaydı açtık. Böylece geçmişteki pozisyon, bölüm ve yönetici bağlantıları ile satış emrinin orijinal çalışan kaydı korundu. PostgreSQL testleriyle aynı güne transferi, geçersiz referansları ve ikinci açık atamayı reddettiğimizi; geçerli transferde eski atamanın son gününün yeni atamanın başlangıcından bir gün önce olduğunu ve ayrılan çalışanın yeni satış emri oluşturamadığını doğruladık.

**Ek sınır testi:** Geçici PostgreSQL veritabanında yönetici transferinin başladığı D tarihinde eski yönetici ataması reddedildi, D−1 tarihinde kabul edildi. Çalışanın transferinden sonra önceki atama D−1 ve eski yönetici referansıyla görünür kaldı; D tarihli yeni atama yeni yönetici referansına bağlandı. Test geri alındı.
