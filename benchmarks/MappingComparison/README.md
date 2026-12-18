# Comparación de generadores para Holos.Mapping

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
