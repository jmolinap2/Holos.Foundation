# Informe preliminar del CSV de ventas

**Corrección posterior:** la tabla sintética de estas mediciones utilizó
`timestamp without time zone`, mientras que la migración de Holos declara
`timestamp with time zone`. El candidato y la prueba se corrigieron después.
Los números de este documento no corresponden al código corregido ni sirven
como medición final o para afirmar paridad con la base real.

Fecha 2026-12-21, hora local aproximada 17:48, UTC−5. Foundation base
`45deddaf7144298c7b4d4a0d28251dc9e4215c16`, HolosCoreOps base
`30a49a43f5f84b3a9ac65d840bfdb6dad2aaa837`. El código de esta prueba estaba
sin commit en el momento de medir. Docker Linux x64, PostgreSQL 15-alpine en
contenedor temporal, .NET 11 de imagen local Worker a3a7d8d4c42c y Rust 1.94.

Ambas pruebas consultaron la misma tabla sintética con 10 001 filas elegibles y
generaron un CSV de 659 197 bytes. Se comparó la salida completa y coincidió.
La prueba C# usa Npgsql y ReportCsvBuffer del ensamblado de Holos. Rust usa
tokio-postgres y el candidato de ventas de Foundation. Las consultas tienen
filtros equivalentes para este conjunto, pero no son idénticas. La prueba C#
no ejecuta EF ni el procesador de Holos completo.

En seis procesos por variante, alternando el orden, se descartó la primera
generación y se midieron las 20 siguientes. Con DOTNET_TieredCompilation=0,
el promedio de 120 mediciones fue 15,14 ms en C# y 15,98 ms en Rust, 5,5 %
más tiempo en Rust. Las muestras individuales están en
[sales-samples-async-2026-12-21.json](sales-samples-async-2026-12-21.json).
La versión inicial de Rust usó texto SQL y un cliente síncrono, con promedio
24,89 ms frente a 14,98 ms para C#. Sus
[muestras](sales-samples-2026-12-21.json) son una corrida separada.

No se midió la RAM residente durante estas cargas. No incluye autenticación,
autorización, colas, estados, ejecución del Worker, fallos, cancelación,
conexiones TLS ni múltiples bases reales. No establece equivalencia funcional
ni permite decidir el reemplazo. El orden, los tiempos de arranque de contenedor
y calentamiento de base de datos pueden influir en las muestras.

Tras modificar la lectura para comunicar errores de tipo en lugar de provocar
una excepción de Rust, se repitieron seis procesos por variante. Los promedios
de 120 mediciones fueron 15,10 ms en C# y 16,09 ms en Rust, aproximadamente
6,5 % más para Rust. Los CSV volvieron a coincidir. Las
[muestras finales](sales-samples-final-2026-12-21.json) corresponden al código
vigente de esta prueba.

Una nueva corrida alternada de seis procesos por variante añadió la lectura de
`/proc/self/status` al terminar los 21 reportes. La media de 120 tiempos fue
15,57 ms en C# y 16,31 ms en Rust. La media de seis valores VmRSS finales fue
84,22 MiB en C# y 3,37 MiB en Rust. La media de seis picos VmHWM fue 86,76 MiB
y 3,45 MiB, respectivamente. Las
[muestras](sales-samples-memory-2026-12-21.json) incluyen tiempos y memoria.
Los CSV fueron idénticos. C# deshabilitó compilación escalonada y los procesos
usaron imágenes distintas. Esta es la memoria del programa aislado, sin Worker
ni sus dependencias operativas. Si el Worker C# sigue ejecutándose y se añade
Rust, se deben sumar ambos procesos antes de calcular cualquier ahorro.

Una última ejecución con el guion
[`run-sales-comparison.sh`](run-sales-comparison.sh) verificó seis pares
alternados y comprobó los archivos en cada par. Los promedios fueron 17,21 ms
en C# y 17,44 ms en Rust. Los promedios de VmRSS al finalizar fueron 84,20 MiB
y 3,34 MiB, y los promedios del pico VmHWM fueron 86,76 MiB y 3,43 MiB.
Las [muestras](sales-samples-reproducible-2026-12-21.json) corresponden a esta
ejecución. Requiere un build Release de HolosCoreOps.Tests, Node, Docker,
el SDK .NET 11 y la imagen local del Worker. En Windows se puede usar Git Bash.
El script crea y elimina su propio contenedor PostgreSQL temporal.

## Observación del Worker existente

El contenedor local holos-worker llevaba unas seis horas iniciado, pero no se
controló su actividad anterior ni se comprobó el commit dentro de la imagen.
Entre 22:40:11 y 22:56:10 UTC se obtuvieron 84 muestras, cada 11,5 segundos
aproximadamente. La toma se interrumpió antes de los 30 minutos configurados.
VmRSS promedió 375,44 MiB, con máximo observado de 378,04 MiB. El promedio de
CPU informado por Docker fue 0,124 %, con máximo observado de 1,95 %. El
promedio de conexiones de PostgreSQL fue ocho para todos los clientes,
incluida la conexión empleada por el muestreador. No permite determinar
cuántas eran del Worker. No se midieron tiempos de trabajos ni la cola.

Esta es una observación del entorno existente, no una medición controlada de
reposo ni una comparación con el candidato. Las muestras están en el archivo
local ignorado `obj/worker-baseline-30m.jsonl` y se resumen con
`node benchmarks/worker-resources/summarize.cjs obj/worker-baseline-30m.jsonl`.
