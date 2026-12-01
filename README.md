# MiniShop

MiniShop, mini bir e-ticaret ve sipariş yönetimi uygulamasıdır.

## Docker ile çalıştırma

    docker compose up --build

| Servis | Adres |
|---|---|
| Mağaza | http://localhost:4200 |
| Scalar | http://localhost:5080/scalar |
| Sağlık kontrolü | http://localhost:5080/health |
| Mailpit | http://localhost:8025 |
| RabbitMQ yönetimi | http://localhost:15672 |

Yerel Compose örneğinde yönetici hesabı `admin@minishop.test`, şifresi `ChangeMe-MiniShop-2026`. RabbitMQ hesabı `minishop`, şifresi `minishop-local`. Admin panelindeki **Arka plan işleri** düğmesi Hangfire'ı açar. Compose ayarları yerel geliştirme içindir. Admin şifresi ve JWT imza anahtarı `ADMIN_PASSWORD` ve `JWT_KEY` ortam değişkenleriyle ayarlanabilir.

Müşteri hesabı için mağazada e-posta ile kayıt ol. Mailpit'teki doğrulama bağlantısını açarak şifreyi oluştur. Sipariş onayı da aynı gelen kutusunda görünür.

## Mimari

```mermaid
flowchart LR
    Angular --> API
    API --> Infrastructure
    API --> Persistence
    Infrastructure --> Application
    Persistence --> Application
    Application --> Domain
    Persistence --> PostgreSQL
    Infrastructure --> Redis
    Infrastructure --> RabbitMQ
    Infrastructure --> Mailpit
```

PostgreSQL katalog, hesap ve siparişleri saklar. Redis geçici sepeti, cache ve token'ları tutar. RabbitMQ stok kontrolü sonrasında e-posta ve sepet işlerini tetikler. Hangfire zamanlanmış işleri ve bekleyen sipariş olaylarının yayınlanmasını yönetir.

## Testler

    dotnet test MiniShop.slnx
    cd client
    npm ci
    npm test
    npm run build

Backend testleri .NET 10 SDK gerektirir. Entegrasyon testleri için Docker, Angular için Node.js 24 kullanılır.


## Ekran görüntüleri

![MiniShop ürün kataloğu](docs/minishop-catalog.png)

![MiniShop sipariş geçmişi](docs/minishop-orders.png)
