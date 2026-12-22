# Madurez y distribución de Foundation

## Objetivo

Permitir que HolosCoreOps consuma los paquetes sin instalar herramientas Rust para compilar el producto. La publicación debe construir y probar los ejecutables nativos y distribuirlos dentro de los paquetes correspondientes.

## Plan técnico

1. Construir el generador de `Holos.Mapping` para Windows x64 y Linux x64 en sus plataformas, con una versión de Rust fijada. Incluir ambos ejecutables en el paquete NuGet.
2. Resolver el ejecutable según el sistema y la arquitectura del proceso que ejecuta MSBuild. Emitir un error claro para plataformas no soportadas o archivos ausentes. Preservar los mapas de líneas, YAML, listas anidadas y las opciones existentes.
3. Probar el paquete real restaurándolo en proyectos consumidores limpios sin Rust en el PATH. Verificar compilación incremental, recompilación de mapas modificados y diagnósticos ante entradas inválidas en ambas plataformas.
4. Revisar `Holos.Reports.PostgreSql`, que ya empaqueta un ejecutable Linux x64, y comprobar su publicación, permisos y ejecución. El Worker Rust continúa suspendido.
5. Asegurar pruebas de regresión, documentación de requisitos, versionado y un flujo de publicación que no distribuya paquetes si falla una validación. Las comparaciones de rendimiento deben registrar condiciones y resultados sin prometer mejoras sin medir.

## Criterios de aceptación

- El paquete generado incluye ejecutables probados para Windows x64 y Linux x64 y el consumidor compila mapas sin Rust ni compilador C++.
- Los resultados de generación y las funciones existentes se mantienen, incluidos los mensajes de error y la compilación incremental.
- Una plataforma no soportada recibe un diagnóstico explícito. Las arquitecturas adicionales requieren sus propios binarios y pruebas.
- La publicación queda condicionada a pruebas en ambas plataformas y a la validación de los paquetes producidos. Las versiones incompatibles se identifican claramente.
- Se conservan las pruebas y evidencias históricas que sigan siendo necesarias para reproducir resultados.

## Estado

La distribución de Holos.Mapping desde 0.10.0 incluye los dos ejecutables bajo `tools`. MSBuild copia el correspondiente a su proceso en `obj` y le concede permiso de ejecución en Linux. Se requiere Linux con glibc o Windows x64. Los proyectos que importan directamente el archivo targets desde el repositorio compilan el generador con Rust.

Para validar un paquete local, ejecutar `python test/check-mapping-package.py nupkg 0.10.0` con el SDK .NET 10. La prueba restaura en una caché temporal, ejecuta el mapeo y comprueba la regeneración incremental y el error HOLOS001.

Las etiquetas `vX.Y.Z` publican los paquetes de la solución tras validar el mismo artefacto en ambos sistemas. Para migrar desde 0.9.0, los consumidores de los antiguos adaptadores de seeds deben referenciar Holos.Data y Holos.EFCore y usar los espacios de nombres Holos.Foundation.Data.Seeding y Holos.Foundation.Data.EFCore.Seeding.

Las etiquetas `report-vX.Y.Z` validan por separado la paridad con PostgreSQL, la integridad del ejecutable empaquetado y su respuesta ante una entrada inválida. El consumidor Linux x64 debe conceder permiso de ejecución a holos-sales-csv después de extraerlo.
