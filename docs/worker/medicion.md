# Coordinación de reportes, 2026-12-21 16:43 UTC−5

Linux Docker, imagen local del Worker a3a7d8d4c42c con entrada dotnet
WorkerGate.dll, red deshabilitada. Base histórica 8c2c199 (16:38:13 UTC−5).
Compilar benchmarks/WorkerGate en Release y lib.rs con rustc 1.83
--edition=2021 --crate-type cdylib -O -o libholos_worker.so junto al DLL.
Ejecutar con argumento managed o rust en procesos nuevos (M R R M M R).

| Promedio | C# con bloqueo | Rust por interoperabilidad |
|---|---:|---:|
| Construcción y primer ciclo, 3 procesos | 604,2 µs | 2606,2 µs |
| Millón de ciclos tras 500 mil de calentamiento, 15 muestras | 73,54 ms | 34,43 ms |

Cada ciclo solicita dos veces y termina dos pasadas. En cada proceso también
se comprueban 1000 avisos concurrentes. La primera medida incluye carga del
motor y JIT dentro del intervalo, excluye inicio del proceso. Hay variabilidad
por compilación escalonada. El ahorro medio de 39 ns por ciclo no justifica
activar Rust por defecto. El control es la alternativa administrada del adaptador.
Aquí no se generan reportes ni se mide RAM del servicio. Ver [criterios](paridad-holos.md).

Datos por proceso en µs iniciales y cinco lotes en ms

~~~csv
M,686.2,93.1138,89.1342,73.5893,58.0437,57.7251
R,2405.5,33.4433,32.8453,38.5529,40.2932,35.122
R,3373.5,33.4208,33.0315,32.8894,33.7681,31.9863
M,582.5,84.5385,86.3307,79.8859,56.6782,57.021
M,543.9,85.9141,87.4839,79.4791,56.2286,57.9174
R,2039.7,33.2351,32.709,33.4143,32.9283,38.7813
~~~
