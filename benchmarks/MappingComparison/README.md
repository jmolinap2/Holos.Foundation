# Comparación de generadores para Holos.Mapping

## Compilación de ocho módulos de HolosCoreOps

El 23 de diciembre de 2026 se compilaron los ocho proyectos de aplicación que
referencian Holos.Mapping en Windows x64 con .NET 11 y configuración Release.
Se usó MSBuild en serie con `BuildProjectReferences=false` y dependencias ya
compiladas. Antes de cada ronda se apartó únicamente la carpeta
`obj/Release/net11.0/HolosMapping` de cada módulo, obligando a regenerar los
77 mapas. Se verificó el recuento de salidas y el resumen de rendimiento de MSBuild.

| Paquete | Tiempo de las tres compilaciones (s) | Mediana total | Mediana de GenerateHolosMappings |
| --- | --- | ---: | ---: |
| 0.10.2 | 30,118 / 16,008 / 16,520 | 16,520 s | 14,107 s |
| 0.10.3-local.20261223.1 | 5,300 / 3,982 / 3,979 | 3,982 s | 1,731 s |

Las tres ejecuciones de la versión publicada precedieron a las tres de la local.
El primer tiempo de cada grupo fue mayor. La mediana de CoreCompile se mantuvo
cerca de un segundo. El ahorro medido corresponde a regenerar todos los mapas
en esos proyectos. No representa una compilación de toda la solución, un cambio
de un solo archivo ni el tiempo de respuesta de las API.

## Generación por proyecto

Desde la raíz, ejecutar `py benchmarks/MappingComparison/batch.py` con Python 3,
Rust y el enlazador disponibles. Por defecto lee los mapas YAML de la carpeta
`aspnet-core/src/Modules` del repositorio vecino HolosCoreOps. Se puede pasar
otra carpeta de módulos como primer argumento.

El 22 de diciembre de 2026, en Windows x64 con Rust 1.100.1 GNU y optimización
`-O`, los 77 mapas de 8 proyectos produjeron C# idéntico byte por byte.

| Ejecución | Procesos | Mediana | Mínimo | Máximo |
| --- | ---: | ---: | ---: | ---: |
| Por mapa | 77 | 3613 ms | 3511 ms | 3821 ms |
| Por proyecto | 8 | 435 ms | 385 ms | 455 ms |

El script alterna el orden durante seis rondas tras una de calentamiento.
Elimina las salidas antes de cada medición e incluye la escritura del manifiesto
en la variante por lotes. Mide el generador en serie y excluye la compilación de
Rust, MSBuild, la compilación C# y la ejecución del ERP.

## Comparación con Roslyn y Mapperly

Desde la raíz en PowerShell 7.4 o posterior sobre Windows con .NET 10 SDK, NuGet,
rustc y enlazador disponibles, ejecutar `./benchmarks/MappingComparison/Compare.ps1`.
Cada ronda rota el orden. Los artefactos quedan en `obj/run-*` para inspección.

Se mide el proyecto consumidor en Release sin servidor de compilación compartido.
La restauración y la preparación del analizador Roslyn se hacen fuera del cronómetro.
Rust sigue el flujo real de Holos.Mapping que compila mapper.rs en cada salida limpia.
Mapperly usa su paquete 4.3.1. El prototipo Roslyn solo implementa creación plana para
este modelo y no valida entradas. Rust también emite listas y proyección. Estos costes
representan las configuraciones probadas y no aíslan el lenguaje.

- `clean` usa directorios de salida nuevos tras restaurar.
- `unchanged` repite la compilación sin cambios.
- `recompile` cambia AssemblyVersion para recompilar C# sin cambiar el mapa.
- `privateMiB` estima el pico de memoria privada sumando el proceso de build y sus
  descendientes dotnet, csc, rustc, link y mapper cada 50 ms. Puede omitir procesos
  breves. No mide memoria física residente.
- `runtime` mide el mismo bucle de creación de 1.000 DTO en un arreglo preasignado
  por lote. Informa la mediana de nueve series de 1.000 lotes tras cinco de calentamiento
  y los bytes administrados asignados por lote en el hilo. Se validan los cuatro campos
  de cada resultado final fuera del cronómetro. No incluye SQL ni reutilización de DTO.

Para comparar, usar la mediana de cada columna entre rondas. Un mapa pequeño no representa
la compilación de HolosCoreOps ni el trabajo incremental dentro de Visual Studio.

## Medianas locales, tres rondas, SDK 10.0.401

| Generador | Limpia (ms) | Pico privado en limpia (MiB) | Sin cambios (ms) | Recompilación (ms) | µs por lote | Bytes por lote |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Rust actual | 4776 | 198,2 | 1524 | 3041 | 6,938 | 48000 |
| Roslyn experimental | 3268 | 97,8 | 1139 | 2949 | 6,616 | 48000 |
| Mapperly | 3120 | 96,2 | 1279 | 3452 | 5,669 | 48000 |

Las medianas de ejecución de Rust variaron entre 5,292 y 13,494 µs por lote.
La dispersión impide atribuir las diferencias pequeñas al generador.
