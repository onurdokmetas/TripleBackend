# Kubernetes

Henüz sunucuda kullanılmıyor; test ve canlı systemd ile çalışıyor (`deploy/README.md`).

- `base/`: ortak tanımlar. `test/` ve `prod/`: yalnız farklar. Çıktıyı görmek: `kubectl kustomize deploy/k8s/test`
- PostgreSQL küme dışında, sunucuda kalır. nginx ve TLS de öyle.
- **Tek kopya, `Recreate`:** maçlar, kuyruk ve sohbet bellekte. İkinci kopya için önce bunların ortak bir yere taşınması gerekir.
- `migrate` init container'ı şemayı günceller; başarısızsa sunucu başlamaz.
- `/health` = süreç yaşıyor (liveness), `/health/ready` = veritabanına ulaşıyor (readiness).

Şifreler depoda yoktur, her namespace'te elle oluşturulur:

- `triple-backend`: `.env` dosyasındaki değerler
- `triple-backend-play` (isteğe bağlı): Google Play hizmet hesabı dosyası
