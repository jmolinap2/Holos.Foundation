# Resultados de la bifurcación

Pruebas locales del 23 de diciembre de 2026 con PostgreSQL 17 aislado. No son mediciones de producción.

El aprovisionamiento con la bifurcación completó 85 verificaciones de API y 33 pruebas automatizadas. El Host y el Migrator publicados utilizaron los ensamblados construidos desde la bifurcación. La evidencia está en HolosCoreOps, en `docs/validacion/evidencia-e2e/aprovisionamiento-tenants-fork-20261223-155722.txt`.

La comparación de migraciones EF y del plan generado produjo la misma huella de 6336 elementos con el proveedor oficial y con la bifurcación. La instantánea cubre objetos y datos de migración, pero no demuestra la integridad de todos los seeds y escenarios de producción.

En una prueba de 200 000 identificadores SQL, las medianas de dos procesos fueron 10,555 y 10,726 ms con el proveedor oficial y 9,063 y 9,138 ms con la bifurcación. Las asignaciones medidas fueron 9 760 040 y 4 640 040 bytes respectivamente. En 100 consultas SELECT 1 los tiempos se solaparon y las asignaciones fueron iguales. Estos resultados no demuestran una mejora del rendimiento integral de Holos.

Las cuatro altas con el fork tardaron 3996, 2220, 2441 y 2230 ms. En una ejecución posterior con el proveedor oficial tardaron 4007, 2531, 2333 y 2633 ms. Excluyendo el primer alta, los promedios fueron 2297 y 2499 ms respectivamente. Son tres muestras por versión, en ejecuciones consecutivas sin alternancia. La variabilidad impide concluir que la diferencia se mantenga en producción.
