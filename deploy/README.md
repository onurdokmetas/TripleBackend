# Sunucu kurulumu

Tek Ubuntu sunucuda iki ayrı uygulama: **test** (Staging, port 5001, `triplecardtest` veritabanı)
ve **canlı** (Production, port 5000, `triplecard` veritabanı). Ortak olan tek şey PostgreSQL sunucusu.

Aşağıdaki komutlar sunucuda `root` olarak çalıştırılır; aksi belirtilmedikçe.

---

## 1. .NET runtime

```bash
wget https://packages.microsoft.com/config/ubuntu/24.04/packages-microsoft-prod.deb -O /tmp/ms-prod.deb
dpkg -i /tmp/ms-prod.deb && rm /tmp/ms-prod.deb
apt update
apt install -y aspnetcore-runtime-10.0
dotnet --list-runtimes
```

SDK gerekmez; sunucuda derleme yapmıyoruz. `24.04` yerine kendi sürümünü yaz (`lsb_release -rs`).

## 2. Servis kullanıcısı ve klasörler

```bash
adduser --system --group --no-create-home triplecard
adduser --system --group --no-create-home --home /nonexistent triplecard-test
mkdir -p /var/www/triplecard-test /var/www/triplecard-prod /etc/triplecard
chown -R triplecard-test:triplecard-test /var/www/triplecard-test
chown -R triplecard:triplecard /var/www/triplecard-prod
chmod 750 /var/www/triplecard-test /var/www/triplecard-prod
```

Uygulama kendi adına çalışır; root olarak servis çalıştırma.

**Test ve canlı ayrı kullanıcılardır**, hem Linux'ta (`triplecard-test` / `triplecard`) hem
PostgreSQL'de (`triplecard_test` / `triplecard`), parolaları da farklıdır. Teste CI kurulum yapar;
orada çalışan kod canlı veritabanına ve `prod.env`'e erişememeli. Bu yüzden
`appsettings.Production.json` test klasörüne konmaz ve iki veritabanında da
`REVOKE ALL ON DATABASE … FROM PUBLIC` uygulanmıştır.

## 3. Canlı veritabanını aç

Test veritabanı (`triplecardtest`) zaten var. Canlı için:

```bash
sudo -u postgres psql -c "CREATE DATABASE triplecard OWNER triplecard;"
```

## 4. Secret dosyaları

`test.env.example` ve `prod.env.example` dosyalarını sunucuya kopyala, doldur:

```bash
# /etc/triplecard/test.env ve /etc/triplecard/prod.env oluşturulduktan sonra
chown root:triplecard-test /etc/triplecard/test.env
chown root:triplecard /etc/triplecard/prod.env
chmod 640 /etc/triplecard/*.env
```

İmza anahtarı üretmek için: `openssl rand -base64 48`

Test ve canlı **farklı** `Jwt__SigningKey` kullanmalı. Aynısını kullanırsan test ortamında
üretilmiş bir token canlıda da geçerli olur.

## 5. Yayınla ve kopyala (kendi makinenden)

```bash
dotnet publish -c Release -o ./publish
```

```bash
scp -r ./publish/* root@SUNUCU_IP:/var/www/triplecard-test/
scp -r ./publish/* root@SUNUCU_IP:/var/www/triplecard-prod/
```

Aynı çıktı ikisine de gider; ortamı ayıran şey systemd'deki `ASPNETCORE_ENVIRONMENT`.
Bu ilk kurulum içindir (servisler henüz çalışmıyor). Servis çalışırken kopyalamak için
**9. Güncelleme**'deki sırayı kullan: önce durdur, sonra kopyala.

Kopyalama sonrası sahipliği düzelt:

```bash
chown -R triplecard-test:triplecard-test /var/www/triplecard-test
chown -R triplecard:triplecard /var/www/triplecard-prod
chmod 750 /var/www/triplecard-test /var/www/triplecard-prod
```

## 6. Veritabanı şeması

`dotnet ef` sunucuda yok. `migrate.sql` idempotent üretildi, tekrar tekrar çalıştırılabilir:

```bash
sudo -u postgres psql -d triplecardtest -f /tmp/migrate.sql
sudo -u postgres psql -d triplecard     -f /tmp/migrate.sql
```

Yeni migration ekledikçe şunu çalıştırıp dosyayı güncelle:

```bash
dotnet ef migrations script --idempotent -o deploy/migrate.sql
```

## 7. systemd servisleri

```bash
cp triplecard-test.service triplecard-prod.service /etc/systemd/system/
systemctl daemon-reload
systemctl enable --now triplecard-test triplecard-prod
systemctl status triplecard-test triplecard-prod
```

Log:

```bash
journalctl -u triplecard-test -f
```

Doğrulama (sunucudan):

```bash
curl http://127.0.0.1:5001/health
curl http://127.0.0.1:5000/health
```

## 8. nginx + TLS

```bash
apt install -y nginx
cp nginx-websocket-map.conf /etc/nginx/conf.d/websocket-map.conf
cp nginx-triplecard.conf /etc/nginx/sites-available/triplecard
ln -s /etc/nginx/sites-available/triplecard /etc/nginx/sites-enabled/
rm -f /etc/nginx/sites-enabled/default
nginx -t && systemctl reload nginx
```

Domain kayıtları **A kaydı** olmalı; registrar'ın "web yönlendirme" hizmeti işe yaramaz
(POST gövdesi, `Authorization` başlığı ve WebSocket upgrade taşınmaz, certbot doğrulaması
sunucuya ulaşmaz). Natro DNS panelinde `api` ve `test-api` adlarını sunucu IP'sine
A kaydıyla bağladıktan sonra:

```bash
apt install -y certbot python3-certbot-nginx
certbot --nginx -d api.triplecard.site -d test-api.triplecard.site
```

Firewall:

```bash
ufw allow 'Nginx Full'
ufw status
```

5000, 5001 ve 5432 **dışarı açılmaz**; hepsi loopback üzerinden nginx ile konuşur.

## 9. Güncelleme

**Test ortamı otomatik:** `main`'e giden her push'ta testler geçerse GitHub Actions
(`.github/workflows/ci.yml`) paketi sunucuya verir, oradaki `/usr/local/sbin/triplecard-deploy`
kurar: yedek → stop → migration → kopyala → start → `/health`. Bağlı oyuncu kurulumu durdurmaz.
Adımlardan biri başarısızsa önceki dosyalar geri konur; **şema geri alınmaz**, migration öncesi
döküm `/root/backups/cd-test/` içinde kalır (son 5 kurulum). Bu yüzden migration'lar eski kodla da
çalışabilmeli: kolon silmeyi, onu kullanmayan sürümden sonraya bırak.

- Betiğin kaynağı `deploy/triplecard-deploy.sh`. Değişince elle kurulur, CI kendini güncelleyemez:
  `install -o root -g root -m 755 triplecard-deploy.sh /usr/local/sbin/triplecard-deploy`
- CI, `deploy-test` kullanıcısıyla girer; anahtarı `authorized_keys` içinde `restrict,command=…` ile
  yalnız bu betiğe bağlıdır. Özel anahtar GitHub'da `test` ortamının `DEPLOY_TEST_SSH_KEY` secret'ı.
- Kurulu commit: `/var/www/triplecard-test/REVISION`. Log: `journalctl -t triplecard-deploy`.

**Canlı elle başlatılır:** GitHub → Actions → "Deploy to production" → Run workflow. Testte çalışan
paketin aynısını kurar (derleme yok); `commit` boşsa `main`'de geçen son CI çalışması. Eski bir
commit'in tam kimliği yazılırsa o sürüme dönülür (paketler 90 gün saklanır), ama şema geri gitmez.
Kullanıcısı `deploy-prod`, secret'ı `production` ortamında `DEPLOY_PROD_SSH_KEY`, yedekler
`/root/backups/cd-prod/`. Bağlı oyunculara bakılmaz; bellekteki maçlar düşer.

Aşağısı elle kurulum, CI kullanılamadığında:

**Çalışan sürecin DLL'inin üstüne yazma.** `scp`/`cp` dosyayı yerinde değiştirir; süreç onu
bellek eşlemiyle açık tuttuğu için `BadImageFormatException` ile çöker (31 Ekim 2026'da canlıda
oldu). Sıra her zaman: **stop → kopyala → start**.

```bash
dotnet publish TripleBackend/TripleBackend.csproj -c Release -o ./publish
ssh root@SUNUCU_IP 'systemctl stop triplecard-test'
scp -r ./publish/* root@SUNUCU_IP:/var/www/triplecard-test/
ssh root@SUNUCU_IP 'chown -R triplecard:triplecard /var/www/triplecard-test && systemctl start triplecard-test && systemctl is-active triplecard-test'
curl -s https://test-api.triplecard.site/health
```

Test ortamında doğruladıktan sonra aynısını `-prod` için tekrarla. Canlıda durdurmadan önce:

- bağlı oyuncu ve süren maç var mı bak (`ss -tn state established '( sport = :5000 )'`) — yeniden
  başlatma bellekteki maçları ve kuyruğu siler;
- çalışan sürümü yedekle: `cp -a /var/www/triplecard-prod /root/backups/triplecard-prod-app-$(date +%Y%m%d-%H%M)-before-<iş>`.
