# Candidato de reporte CSV de ventas

Estado: **preliminar, no recomendado para producción.** Se compila a un ejecutable nativo
(`holos-sales-csv`, Linux x64) y a una biblioteca Rust. El paquete NuGet
`Holos.Reports.PostgreSql` solo se publica al crear una etiqueta `report-v*`; no existe
ninguna publicación y no hay una decisión de publicarla.

Implementa únicamente la lectura y el CSV del resumen de facturas de venta.
El llamador aporta una conexión PostgreSQL y las compañías ya autorizadas, y es responsable
de credenciales, autorización, transacciones, cancelación, estados, reintentos y ciclo de
vida de los trabajos.

## Limitaciones

- El ejecutable se conecta **sin TLS** (`NoTls`). Solo sirve para bases locales de prueba o
  redes de confianza; HolosCoreOps lo usa únicamente con `SslMode=Disable`.
- Recibe las credenciales por stdin, con un máximo de 64 KB, y no las escribe en logs.
- Las mediciones (`benchmarks/worker-resources/medicion-ventas-2026-12-21.md`) no muestran
  mejora de tiempo frente a C# (≈17,2 ms contra ≈17,4 ms). La memoria del proceso aislado es
  menor, pero el Worker sigue ejecutándose, así que no hay ahorro neto demostrado.
- No hay comparación contra EF con datos reales ni validación del flujo completo del Worker.

## Pruebas

Unitarias: `cargo test --locked`. Paridad con PostgreSQL (requiere una base temporal vacía,
porque crea el esquema `sales` y una tabla):

```
HOLOS_REPORT_TEST_DATABASE=postgresql://usuario:clave@host/base \
  cargo test --locked --test postgres_parity -- --ignored
```

Requiere Rust 1.94 o posterior. Eliminar la base temporal después.
