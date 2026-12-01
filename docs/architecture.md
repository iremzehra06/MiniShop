# Neden Onion Architecture?

Domain, stok kurallarını ve sipariş durum geçişlerini tanımlar. Application, katalog kullanım akışlarını ve dış servis arayüzlerini tutar. Persistence PostgreSQL erişimini, Infrastructure Redis, RabbitMQ ve SMTP erişimini sağlar. API bağımlılıkları birleştirir ve HTTP sözleşmesini sunar.

Sipariş kaydı, yayın durumu ve sepet sürümü aynı veritabanında tutulur. Hangfire bekleyen kayıtları yeniden yayınlayabilir. Consumer stok güncellemesinde veritabanı eşzamanlılık kontrolü, sepet temizliğinde Redis sürüm kontrolü kullanır.

Refresh token'lar Redis'te özet anahtar ve TTL ile saklanır. Yenilemede eski token atomik olarak tüketilir. Redis süresi dolan anahtarları siler. Hangfire süresiz kalmış token anahtarlarını temizler.
