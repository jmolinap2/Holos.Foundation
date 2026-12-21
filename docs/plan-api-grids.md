# Plan técnico de consultas, recursos de API y grids

Este documento desarrolla el frente de consultas y tablas del [plan general de rendimiento](plan-rendimiento.md).
La numeración de fases es interna a este frente.

Propuesta del 21 de diciembre de 2026. Estado inicial pendiente de medir en Holos.
Este documento sirve para implementar y revisar cambios. Cada entrega debe enlazar su
evidencia y actualizar el estado de la fase correspondiente.

| Referencia inicial | Commit | Fecha y hora del commit |
| --- | --- | --- |
| Holos.Foundation | 5e23ba1 | 2026-12-21T09:37:44-05:00 |
| HolosCoreOps | b2645d89 | 2026-12-21T09:21:52-05:00 |

Antes de intervenir en HolosCoreOps, revisar su AGENTS.md, docs/estandar-visual-ui-ux.md,
docs/arquitectura/catalogo-parametros.md, docs/operaciones/rendimiento-y-presupuesto-de-recursos.md
y docs/validacion/rendimiento. Buscar correcciones en el historial de cada archivo y
convertir el caso corregido en una prueba reproducible antes de cambiarlo. Registrar las
revisiones efectivamente probadas aunque difieran de estas referencias.

## Decisión y motivos

Seguir una interacción desde la búsqueda hasta la primera fila utilizable. Medir cuánto
cuesta consultar, materializar, serializar, transferir y dibujar. Empezar con un listado
operativo de uso frecuente y una tabla analítica grande, elegidos por volumen y coste medidos.
Registrar ruta, endpoint, datos y motivo de selección antes de programar.

Una consulta que devuelve todas las entidades consume recursos incluso si Angular solo
dibuja veinte filas. Una proyección paginada puede reducir trabajo en varias capas.
Si la API ya devuelve solo lo necesario, revisar el plan SQL, el conteo, las consultas
repetidas y el coste de renderizado antes de añadir otra abstracción. Un menor volumen
asignado por petición puede coexistir con la misma RAM residente en reposo.

| Responsabilidad | Ubicación y decisión |
| --- | --- |
| Paginación y proyección | Reutilizar ToPagedProjectionAsync en Foundation para expresiones traducibles. Conservar ToPagedResultAsync cuando el mapeo requiera lógica en memoria hasta demostrar equivalencia. |
| Contrato de consulta | Foundation aporta tipos y validación genérica. Holos define campos permitidos, permisos, contexto, proyecciones y reglas de negocio. Mantener los DTO actuales en la primera entrega. |
| Cliente | Foundation Web mantiene utilidades TypeScript independientes de Angular. Holos adapta sus proxies y conserva la propiedad del estado de pantalla. |
| Operación | Extender holos-operational-grid y HolosPagedListController, que ya paginan y descartan respuestas obsoletas. Mantener plantillas, sugerencias, toolbar y acciones. |
| Análisis | Extender app-holos-smart-table sobre AG Grid Community. Conservar el pie, los formatos y las acciones. Confirmar licencia y coste de cada extensión. |

## Contrato de extremo a extremo

1. Resolver identidad y tenant en servidor. En operaciones de compañía validar X-Company-Id
   y el giro cuando corresponda. Conservar los flujos de Host y tenant sin compañía.
   Probar dos tenants con bases independientes y el tenant inicial compartido.
2. Validar filtros, operadores, orden y tamaño de página contra opciones permitidas por
   endpoint. Traducir identificadores públicos a expresiones conocidas. Rechazar campos
   desconocidos, negativos y tamaños excesivos según el contrato vigente. Evitar SQL
   construido desde texto del navegador. Ocultar una columna nunca concede acceso a ella.
3. Aplicar autorización y filtros antes de contar, sumar o paginar. Ordenar con una clave
   única como desempate. Proyectar los campos contratados, incluyendo claves de acciones,
   y comprobar el SQL emitido. Evitar consultas por fila. Propagar cancelación hasta EF
   cuando el flujo lo permita. Documentar consistencia ante escrituras entre conteo y página.
4. Definir por pantalla si el pie representa página, filtro completo o informe original.
   Preservar esa semántica. Ejemplo de total filtrado con 103 coincidencias y páginas de
   25 filas, la quinta página muestra 3 filas y el total incluye las 103. Una exportación
   completa aplica los mismos permisos, filtros y orden aunque se ejecute en segundo plano.
5. Reiniciar la página al modificar búsqueda, filtros u orden. Al cambiar de compañía,
   cancelar cargas, limpiar filas y selección e ignorar respuestas anteriores incluso si
   llegan tarde. Al desmontar la vista, cancelar sin destruir el controlador reutilizable.

## Entregas y criterios de aceptación

Cada fila es una entrega independiente. Las fases 1 y 2 parten de la misma referencia.
Activar por pantalla y conservar la ruta previa durante la comparación.

| Fase pendiente | Cambio y razón | Prueba para aceptar |
| --- | --- | --- |
| 0. Referencia | Correlacionar petición, SQL y renderizado con identificador técnico. Evitar datos personales, parámetros sensibles y cadenas de conexión en logs. | Reproducir ambos pilotos, registrar métricas y ejecutar con instrumentación equivalente en ambas variantes. |
| 1. API | Proyectar y paginar antes de materializar. Investigar conexiones ociosas por base y objetos retenidos si crece la memoria en reposo. | Igualdad de JSON, permisos, orden, conteo y totales. Comandos SQL acotados al aumentar filas por página. Medir bytes asignados, conexiones y RAM tras inactividad. |
| 2. Tabla analítica | Activar filtros numéricos y de fecha según formato. Usar altura limitada y virtualización para listados grandes según el umbral medido. | Probar negativos, ceros, nulos, fechas cerca de medianoche, cambio de zona, decimales de tenant y celdas vacías del pie. Verificar primera y última fila, foco, scroll, impresión y altura explícita. A igual ventana las filas DOM deben estabilizarse al multiplicar el volumen por diez. |
| 3. Grid operativo | Añadir orden múltiple, filtros combinados, columnas visibles, fijas y reordenables, vistas guardadas y navegación por teclado. | Orden global estable entre páginas con valores repetidos. Preferencias por usuario, tenant, compañía, pantalla y versión, con restablecimiento y descarte de campos retirados. Verificar teclado, temas y traducciones ES, EN y PT-BR. |
| 4. Tráfico y memoria | Compartir lecturas idénticas en curso solo si se observan duplicados. Evaluar caché acotada y pools por separado. | Dos consumidores equivalentes generan una lectura. Un error permite reintentar. Un cambio de permiso, usuario, compañía o tenant impide reutilizar la respuesta previa. Medir coste de invalidar y límite de memoria. |
| 5. Procesamiento masivo | Exportar por bloques y controlar tamaño durante generación. Comparar concurrencia limitada del Worker con la actual. | Archivo completo y equivalente, cancelación y limpieza tras fallo. Superar el presupuesto debe fallar sin publicar un archivo parcial. Medir pico de RAM, CPU y espera de cola. |
| 6. Funciones avanzadas | Entregar por separado selección entre páginas, edición, pegado, deshacer, agrupación, pivot, detalle, gráficos, formato condicional y actualización incremental. | Especificar permisos y comportamiento por pantalla. Revalidar selección y versiones al guardar. Probar conflictos, filas eliminadas, reconexión, datos inválidos y ausencia de escrituras duplicadas. |

La [medición de Foundation Web](../web/README.md) usa una espera sintética. RequestDeduplicator
comparte el resultado y el error, y abandonar un consumidor no cancela la operación compartida.
Incluir identidad, alcance, permisos vigentes, idioma y consulta normalizada en la clave.
Invalidar tras escritura o cierre de sesión y evitar que una respuesta tardía repueble la caché.
ScopedCache limita entradas, pero el tamaño de cada valor también importa.

Para Rust o WebAssembly exigir un perfil que localice trabajo intensivo de CPU y comparar
el recorrido completo, incluidas copias, arranque, memoria nativa y empaquetado. Mantener
la implementación existente si la ganancia se pierde en la integración. Para altas de
inquilinos medir una base independiente tras 30 minutos de inactividad, sin clonar una base
maestra. Este escenario tiene su propio resultado y no se extrapola desde un listado.

## Protocolo de medición y decisión

1. Usar Release y frontend de producción, mismo equipo, versiones, límites, datos sintéticos
   reproducibles y concurrencia. Registrar estado de cachés y de PostgreSQL. Reiniciar el
   proceso de API para cada primera petición fría. Una base con caché caliente debe quedar
   identificada. Separar inicio de proceso, primera petición, carga sostenida y reposo.
2. Protocolo inicial propuesto por variante y piloto, cinco arranques independientes y dos
   tandas alternadas de 100 peticiones calientes tras cinco de calentamiento. Medir un
   usuario y carga concurrente representativa por separado. Probar vacío, página parcial,
   empates, búsqueda sin resultados y volumen grande. Conservar muestras y errores.
3. Publicar promedio, mediana y rango por escenario, p95 solo en tandas suficientes.
   Registrar CPU, throughput, GC, heap, asignaciones, RAM residente inicial, pico y tras
   reposo, conexiones, consultas, bytes HTTP, filas DOM y tiempo hasta interacción.
   Separar API, Worker, PostgreSQL y navegador. Evitar atribuir a una petición concurrente
   las asignaciones globales del proceso.
4. Elegir la métrica principal antes del cambio. Aceptar una mejora si supera la variación
   observada entre controles en ambas tandas, conserva resultados y cabe en el VPS.
   Si hay ruido o resultados contradictorios, repetir y dejar el resultado indeterminado.
   Una función nueva debe declarar su coste aunque se acepte por su valor funcional.
5. Según el presupuesto actual de Holos, investigar aumentos repetidos de más del 15 %
   en mediana de tiempo o CPU, o más del 20 % en working set. Son alertas provisionales.
   Detener la ampliación ante errores de aislamiento, importes distintos, pérdida de datos,
   crecimiento sostenido sin explicación o exceso del presupuesto absoluto del entorno.
   Volver a la ruta anterior, invalidar el estado incompatible y repetir el caso afectado.

## Registro obligatorio por entrega

Guardar la evidencia de integración en docs/validacion/rendimiento de HolosCoreOps y
enlazarla aquí. Para benchmarks genéricos, adjuntar en Foundation el comando reproducible.
Registrar el SHA completo y la fecha ISO con zona de ambos commits, el árbol Git,
el hash SHA-256 del artefacto y el estado local. Si hay cambios sin commit, identificar
el parche usado. La hora por sí sola no identifica el código medido.

| Campo | Datos que debe completar el responsable |
| --- | --- |
| Hipótesis y alcance | Pantalla, endpoint, correcciones previas, métrica primaria y coste máximo admisible |
| Reproducción | Revisiones, fecha de ejecución, entorno, datos, comandos, concurrencia y muestras crudas |
| Comparación | Antes y después por escenario, unidades, diferencia absoluta y relativa, variación y fallos |
| Validación | Pruebas ejecutadas, controles de acceso, equivalencia funcional y límites pendientes |
| Decisión | Aceptado, indeterminado o revertido, justificación, responsable y procedimiento de reversión |
