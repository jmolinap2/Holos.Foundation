# Rendimiento del mapeo en memoria

Medición local del 22 de diciembre de 2026 con Windows x64, SDK 11.0.101,
.NET 10.0.16, BenchmarkDotNet 0.15.8 y Mapperly 4.3.1.
Ejecutar desde la raíz con Rust y su enlazador disponibles.

```shell
dotnet run -c Release --project benchmarks/Holos.Foundation.Mapping.Benchmarks -- --filter "*DepositBenchmarks*" -i --iterationCount 12 --warmupCount 6 --iterationTime 150
dotnet run -c Release --project benchmarks/Holos.Foundation.Mapping.Benchmarks -- --filter "*FilterBenchmarks*" --iterationCount 12 --warmupCount 6 --iterationTime 150
```

## Depósitos bancarios

Modelo reducido de Tesorería con datos sintéticos. Cada depósito contiene un
identificador y una lista expuesta como `ICollection<T>`. Cada cheque tiene
`Id`, `ReceivedCheckId` y `Amount`. Antes de medir, se comparan los campos
y el orden de cada resultado con el código manual. La referencia anterior
reproduce el C# generado con `Select(...).ToList()`. Ahora el generador usa
`List<T>.ConvertAll` para listas y recorre una vez las demás secuencias.

Cada celda indica tiempo medio en nanosegundos y bytes asignados por depósito.

| Cheques | Holos anterior | Holos actual | Mapperly | C# manual |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 36,56 / 248 | 24,66 / 176 | 26,04 / 176 | 23,91 / 176 |
| 10 | 103,02 / 752 | 75,00 / 680 | 92,35 / 680 | 81,20 / 680 |
| 100 | 567,63 / 5792 | 531,77 / 5720 | 672,60 / 5720 | 609,71 / 5720 |

Las pruebas de depósitos se ejecutaron dentro del mismo proceso. Con 100 cheques
los márgenes de error de la versión anterior y la nueva se solapan
(±74,63 y ±41,22 ns). El ahorro observado de 72 bytes corresponde a cada lista.

## Filtrado con destino reutilizado

De 1000 productos, 500 pasan el filtro. Cada método se ejecutó en su propio
proceso. Con el destino ya poblado, obtener la vista de las posiciones reutilizables
una vez por llamada redujo la media de 1,553 a 1,405 µs por lote. Ambas variantes
asignaron 0 bytes. Materializar primero la lista filtrada tomó 4,762 µs y 4128 bytes.

Estos resultados miden el mapeo después del calentamiento. Excluyen el arranque,
el registro de mapas, las consultas SQL y el resto de la petición HTTP.
