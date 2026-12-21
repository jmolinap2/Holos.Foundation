# Comparación de artefactos disponibles en Linux

Medición del 21 de diciembre de 2026, entre 21:37:25 y 21:37:43 UTC.
Diez observaciones simultáneas de Docker stats, aproximadamente cada dos segundos.
El binario Rust se compiló con rust:1.83-slim y se ejecutó en debian:bookworm-slim.
El Worker existente siguió funcionando con sus tareas habituales, sin cambiar su
configuración, provocar trabajos ni reiniciarlo.

| Indicador | Worker actual | Coordinador Rust experimental |
| --- | ---: | ---: |
| Memoria promedio reportada por Docker | 277,13 MiB | 504,8 KiB |
| Rango de memoria | 277,0–277,3 MiB | 500–520 KiB |
| CPU promedio reportada | 0,102 % | 0,000 % |
| PIDs visibles | 16 | 2 |
| Trabajos de negocio | Configuración habitual de Holos | Ninguno |

La memoria de Docker no es directamente equivalente al working set Windows
publicado previamente. La captura es breve y no mide reposo estabilizado de
30 minutos. El cero de CPU refleja la precisión del contador, no ausencia absoluta
de consumo. Tampoco se midió tiempo de ejecución de trabajos equivalentes.

## Decisión

El coordinador Rust tiene un consumo pequeño como proceso aislado. La diferencia
no representa ahorro de un reemplazo, porque faltan sus funciones de negocio.
La integración de este prototipo mantendría el Worker C# y añadiría otro proceso.
Por ello no se aplica como sustituto. La comparación funcional y de rendimiento
del reemplazo completo sigue pendiente.

Ejecutar desde la raíz `node experiments/worker-rust/compare.cjs`. Requiere Docker
y un contenedor holos-worker existente. Compila el candidato, toma diez muestras
y elimina únicamente el contenedor temporal creado. Los datos crudos se guardan
en obj/rust-comparison. El script no extrae variables de entorno ni credenciales.
Las [muestras conservadas](comparacion-linux.csv) permiten comprobar los promedios.
