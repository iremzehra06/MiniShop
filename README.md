# MiniShop
MiniShop, mini bir e-ticaret / sipariş yönetim sistemidir.


## Katalog API'sini çalıştırma

    docker compose up -d postgres
    dotnet run --project src/MiniShop.API --urls http://localhost:5080

Scalar arayüzü http://localhost:5080/scalar adresinde açılır. API, ilk çalıştırmada veritabanı migration'larını uygular.
