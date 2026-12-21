# Foundation Web

Base experimental de TypeScript para navegadores y Node.js. La API no depende de Angular.
Está en desarrollo y no se ha publicado en npm.

Desde esta carpeta, ejecutar `pnpm install`, `pnpm test` y `pnpm benchmark`.

`RequestDeduplicator<T>` comparte únicamente operaciones pendientes. El consumidor
construye una clave que incluya usuario, tenant, compañía y todos los parámetros que
afecten la respuesta. Usar solo cuando compartir el resultado y el fallo sea correcto.
No cancela la operación al abandonar un consumidor ni almacena respuestas.

`ScopedCache<T>` exige usuario, tenant, compañía y clave. Tiene capacidad limitada,
expiración por entrada y expulsión de la entrada menos usada. Invalidar explícitamente
al cerrar sesión, cambiar permisos o modificar datos. La caché guarda referencias
mutables y no sustituye la autorización del servidor. El tiempo se comprueba al leer.
No usar datos sensibles sin una política adecuada para la aplicación.

## Medición inicial

Ensayo sintético local del 21 de diciembre de 2026 con Node 24.14.0 y pnpm 11.2.2.
Cada ronda lanza 50 operaciones concurrentes idénticas, con una espera artificial
de 5 ms. Después de cinco rondas de calentamiento se midieron 30 por variante,
alternando el orden.

| Variante | Operaciones ejecutadas por ronda | Promedio | Mediana | p95 |
| --- | ---: | ---: | ---: | ---: |
| Sin compartir | 50 | 15,52 ms | 15,95 ms | 20,12 ms |
| Compartidas | 1 | 15,48 ms | 15,71 ms | 18,87 ms |

La reducción de operaciones es verificable para solicitudes simultáneas con la
misma clave. La espera sintética no demuestra una mejora de latencia ni de RAM
en Holos. Falta medir HTTP real, renderizado y memoria en navegador.
