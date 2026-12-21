# Plan general de rendimiento de Holos.Foundation y HolosCoreOps

21 de diciembre de 2026 · Propuesta técnica · Punto de partida de Foundation
74f7f51 y referencia de integración HolosCoreOps b2645d89. Estos identificadores
ubican la documentación. Cada ensayo debe identificar sus propios binarios.

## Objetivo y reparto de responsabilidades

Reducir el coste de operar el ERP en un VPS compartido y el tiempo que espera el
usuario. Los escenarios prioritarios son una alta aislada con base propia, una
sesión de trabajo interactiva y el procesamiento de fondo mientras la API atiende
peticiones. Medir también el coste de compilar, desplegar y arrancar.

Foundation mantiene algoritmos, contratos genéricos, instrumentación y benchmarks
reproducibles. HolosCoreOps mantiene autorización, reglas fiscales, transacciones
de negocio, configuración, pantallas y pruebas de integración. Los nombres de
herramientas propuestos abajo describen responsabilidades. Crear un paquete nuevo
solo cuando exista una frontera reutilizable y una prueba de consumo independiente.

## Orden de ejecución

1. Capturar referencias por proceso y trazas de los escenarios. Registrar el cuello
   de botella dominante y el presupuesto absoluto disponible en el VPS.
2. Atacar primero el trabajo repetido o evitable en API, Worker y PostgreSQL.
   Medir cada modificación aislada para saber qué conservar si aparecen regresiones.
3. Optimizar los recorridos completos de alta, lectura, importación y reporte.
   En paralelo, medir inicio de Angular y compilaciones con caché fría y caliente.
4. Evaluar caché, concurrencia, Rust y transporte binario cuando persista un coste
   atribuible. Estas opciones añaden memoria, invalidación o mantenimiento.
5. Integrar primero en un consumidor, comprobar convivencia con versiones previas,
   ensayar reversión y extender a los demás flujos que compartan el mismo problema.

La prioridad entre frentes se decide por tiempo acumulado, pico de RAM y frecuencia
real. Un ahorro de arranque ocasional puede tener menos impacto que una consulta
que se repite en cada ciclo del Worker. Una alta lenta merece medición propia.

## A. Diagnóstico, RAM y CPU de API

**Decisión.** Reutilizar MemoryDiagnostics, PerformanceRegressionGuard y
QueryPerformanceGuard. Completar MemoryBudgetGuard y AllocationProfiler solo para
los datos que falten. Correlacionar HTTP, EF, servicios externos y serialización
con un identificador de operación. Registrar duración, resultado, comandos, filas
y bytes con etiquetas de cardinalidad limitada. Excluir SQL sensible y datos personales.

**Experimento.** Medir API sola y junto al Worker, al arrancar, tras 30 minutos
sin tráfico, con carga sostenida y después de retirarla. Separar RAM residente,
heap vivo, asignaciones por segundo, pausas GC, CPU, hilos, conexiones y memoria
del contenedor. Si crece el heap, identificar objetos retenidos y su propietario.
Si solo crece la RAM residente, investigar buffers nativos, JIT y pools. Comparar
Serialización JSON y compresión con el mismo contenido, incluidos decimales y fechas.

**Aceptación.** Repetir ciclos carga-reposo y descartar crecimiento continuo sin
explicación. Para declarar ahorro permanente debe bajar la RAM estabilizada con
la misma carga y rendimiento. Para declarar ahorro de asignaciones medir bytes por
operación aislada. Medir también el coste de activar el diagnóstico. Retirar la
instrumentación costosa del camino habitual si altera la comparación.

## B. Worker, concurrencia y aislamiento de recursos

**Decisión.** Medir ciclos vacíos, colas SRI, reportes y expiraciones por tenant.
TenantResourceManager y BackgroundWorkScheduler deben limitar trabajo global y por
inquilino según capacidad medida. Un lote pequeño por base puede sumar mucha RAM
cuando crece el número de bases. Mantener exclusión, vencimiento de reservas de
trabajo, reintentos e idempotencia. Revisar la evidencia previa antes de volver
a cambiar la duración de los ámbitos de inyección de dependencias.

**Aceptación.** Comparar cola vacía, ráfaga y carga mixta con un tenant lento.
Registrar CPU ociosa, RAM estabilizada, consultas por ciclo, edad del trabajo más
antiguo, espera del último tenant y latencia de API. Interrumpir y reiniciar un
trabajo en laboratorio. Comprobar recuperación, ausencia de efectos fiscales
duplicados y progreso de todos los tenants. Restaurar límites previos si empeora
la espera o se agotan las conexiones.

## C. PostgreSQL, EF Core y bases independientes

**Decisión.** Inventariar pools efectivos de Host, API, Worker y Migrator.
ConnectionPoolGovernor empieza observando conexiones abiertas, activas, ociosas,
esperas y reaperturas por base. Calcular el máximo agregado por instancias y
reservar capacidad administrativa. Comparar una base activa con accesos dispersos
a muchas bases. Reducir conexiones ociosas solo si compensa el coste de reconexión.

**Consultas.** Usar QueryBudgetGuard para detectar N+1. Evaluar QueryBatcher y
ProjectionEngine mediante proyecciones traducibles, conteos y planes SQL reales.
Comparar modelo compilado de EF si domina la primera consulta. Mantener filtros
de tenant, compañía y borrado lógico, aislamiento y orden determinista. Medir
también lecturas, filas, bloqueos y CPU del servidor. Menos comandos pueden
transferir más datos o cambiar la resolución de permisos.

**Aceptación.** Probar saturación, cancelación, recuperación y nueva petición tras
30 minutos. Verificar aislamiento tras reutilizar conexiones y ausencia de esperas
agotadas. Comparar resultados con la ruta vigente. El ensayo de nombres del balance
del 18 de diciembre descartó agrupar consultas. Reabrirlo requiere una hipótesis
distinta y repetir los casos de compañías autorizadas, duplicadas y denegadas.

## D. Alta de inquilinos, esquema y seeds

**Decisión.** Crear una base propia desde migraciones de confianza, sin clonar una
base maestra. Comparar EF habitual, preparación del plan en proceso y artefacto
preparado durante la compilación. Contabilizar generación, carga, memoria máxima,
aplicación y mantenimiento del artefacto. Mantener EF para actualizar bases existentes.

**Medición.** Desde el clic hasta poder iniciar sesión, correlacionar navegador,
proxy, API, validaciones, creación física, esquema, historial, seeds, permisos,
confirmación y respuesta. Separar primera alta tras reinicio, alta única tras 30
minutos y altas seguidas. Comparar QUA y producción con trazas equivalentes de
operaciones autorizadas, registrando red, disco, CPU y bloqueos. Evitar extrapolar
un benchmark local de esquema a los segundos observados desde la interfaz.

**Aceptación.** Comparar con EF esquema, índices, restricciones, historial,
catálogos, roles y permisos efectivos. Conservar el caso inicial Host con tenant
compartido. Probar artefacto incompatible, SQL con comentario final, interrupción
y reintento controlado. El plan omite callbacks del migrador, por lo que se debe
verificar cada seed explícitamente. Si falla el DDL puede quedar una base vacía.
Registrar el estado y aplicar recuperación controlada sin borrar ni repetir a ciegas.

BulkSeedRunner y SeedDependencyRunner deben reutilizar versiones y transacciones
existentes, detectar ciclos y respetar dependencias. Probar dos ejecuciones y dos
intentos concurrentes. La segunda ejecución válida conserva datos personalizados
y evita duplicados. Comparar BulkUpdate y BulkUpsert con operaciones convencionales
en inserción, actualización, filas idénticas y rollback, incluida auditoría.
Ver [límites y ensayos de esquema](../benchmarks/Holos.Foundation.Schema.Benchmarks/README.md).

## E. Angular, caché, consultas y grids

**Inicio.** Medir compilación de producción, JavaScript inicial y diferido, bytes
transferidos, análisis de scripts, tareas largas y tiempo hasta interacción.
Revisar registro global de AG Grid, estilos, proxies generados y locales de fechas.
Probar carga por ruta y módulos selectivos. Medir también la primera visita a
reportes para detectar trabajo trasladado. Evitar editar proxies generados a mano.

**Sesión.** ReactiveQueryEngine coordina consultas y cancelación. AdaptiveCache y
TenantCache requieren límites de bytes, caducidad e invalidación por escritura,
cambio de permisos y sesión. Medir aciertos y memoria retenida. Evaluar PredictiveLoader
solo si las precargas útiles compensan tráfico desperdiciado. DeltaSync necesita
versiones, bajas y recarga completa al perder eventos. RenderProfiler y WorkerPool
se justifican si hay tareas largas medibles en el hilo principal.

**Aceptación.** Abrir y cerrar rutas repetidamente, cambiar de compañía durante una
carga, revocar permisos, simular desconexión y verificar recuperación sin datos
obsoletos. Comparar memoria retenida, peticiones, primera interacción y navegación
posterior. Mantener idiomas, temas, teclado y precisión de importes. Aplicar el
[contrato y pruebas de los dos grids](plan-api-grids.md) para filtros, selección,
vistas, edición, exportación y análisis. La [prueba web sintética](../web/README.md)
solo acredita deduplicación en ese escenario.

## F. Importaciones, reportes y exportaciones

**Decisión.** StreamingPipeline procesa bloques con límites de memoria y
contrapresión. Separar lectura, validación, persistencia y errores. ReportStreaming
debe controlar tamaño durante la generación. Excel ya recorre una vez las filas
del balance y conserva el libro en memoria. Medir el escritor y el renderizado
RDLC antes de modificar de nuevo la consulta.

**Aceptación.** Usar archivos pequeños, grandes, inválidos y justo por encima del
límite. Registrar filas por segundo, tiempo hasta primer byte, duración total,
pico de RAM y espacio temporal. Probar cancelación, disco lleno y reintento sin
duplicados ni archivos parciales publicados. Respetar atomicidad de cada flujo.
Comparar XML de hojas, estilos, orden, cinco totales decimales del balance y
representación visual del PDF. Repetir con una y varias compañías autorizadas.

## G. Mapping, Rust, WebAssembly y transporte

**Decisión.** Comparar el generador Rust que emite C# con Mapperly, AutoMapper
y código manual en creación, actualización y proyección. Medir compilación,
registro inicial, ejecución, asignaciones y SQL. Mantener compatibilidad con
mapeos personalizados, nulos, colecciones y expresiones IQueryable.

Evaluar Rust nativo para CSV, transformación masiva y codecs. Comparar WebAssembly
con TypeScript y Web Workers incluyendo descarga, copias y arranque. BinaryTransport
debe justificar su coste frente a JSON comprimido y mantener negociación de versión
y retorno a JSON. Incluir empaquetado y pruebas en Windows y Linux.

**Controlador experimental.** Mantener Npgsql como referencia. Antes de adaptar
el proveedor EF, comparar un prototipo ADO.NET sobre rust-postgres con conexión,
comando, lector y transacción. Probar consultas pequeñas, lotes, concurrencia,
TLS, cancelación, rollback, liberación de buffers, tipos nulos, decimal y zonas
horarias. Revisar licencias de dependencias. Avanzar a EF solo con mejora repetible
de latencia y RAM total, paridad funcional y pruebas de migración y aislamiento.

## H. GitHub Actions, distribución y despliegue

**Decisión.** Distinguir minutos facturables acumulados, duración de pared y
capacidad de disco. Comparar caché fría, cambio de fuentes y cambio de dependencias.
Conservar la separación de manifiestos Docker y la caché NuGet existente. Evaluar
compilación compartida de API, Worker y Migrator, reutilización de artefactos y
selección de trabajos según dependencias transitivas.

**Aceptación.** Invalidar cachés al cambiar SDK, lockfiles o configuración. Probar
una modificación transversal que deba ejecutar todos los trabajos. Verificar
pruebas, paquetes, imágenes, arranque y reversión a la versión anterior. Instalar
NuGet y el paquete web desde artefactos limpios en un consumidor independiente.
Registrar versión, hash y disponibilidad real por registro antes de actualizar Holos.

## Evaluación y entrega de evidencia

Los rangos discutidos son hipótesis de exploración. Falta medir la referencia de
cada escenario y fijar su presupuesto antes de aceptar un cambio.

| Métrica | Reducción exploratoria | Comparación |
| --- | --- | --- |
| RAM permanente API / Worker | 30–45 % / 25–40 % | RAM estabilizada por proceso con la misma carga |
| Asignaciones API | 40–65 % | Bytes por operación aislada |
| SQL repetitivo | 50–80 % | Comandos redundantes por flujo equivalente |
| Transferencia de listados | 50–85 % | Bytes comprimidos por recorrido completo |
| Memoria de tablas / tiempo de carga | 60–90 % / 40–75 % | Mismo navegador, volumen y ventana |
| Memoria de importación / exportación | 60–85 % / 50–80 % | Pico con el mismo archivo y concurrencia |
| Tiempo de reportes / minutos de CI | 30–50 % / 30–60 % | Mismo reporte / trabajos equivalentes |

Aplicar el [protocolo y ficha de evidencia](plan-api-grids.md#protocolo-de-medición-y-decisión)
a las peticiones. Para altas, archivos y builds usar ejecuciones independientes
con cantidad justificada por coste y variabilidad. Registrar siempre tiempos
individuales, promedio, mediana y rango en frío y caliente por separado. Publicar
p95 solo con muestras suficientes. Repetir en dos tandas comparables. Si la
variación supera la diferencia observada, marcar el resultado indeterminado.

Para cada frente registrar responsable, hipótesis, revisiones de ambos repositorios,
fecha y hora con zona, árbol, hash de artefacto, entorno, datos, comandos, resultados
crudos, pruebas de regresión y reversión. Enlazar el informe en esta sección.
Ante pérdida de aislamiento, precisión o integridad, detener el despliegue y
restablecer la ruta validada. La mejora de una métrica no compensa esos fallos.

### Evidencia previa que debe consultar el responsable

En HolosCoreOps consultar los siguientes archivos junto con el historial del flujo.

- `docs/operaciones/rendimiento-y-presupuesto-de-recursos.md` para presupuestos y Docker.
- `docs/operaciones/rendimiento-postgresql.md` para diagnóstico de altas desde Angular.
- `docs/validacion/rendimiento/seguimiento-2026-12-18.md` para altas, balance y Excel.
- `docs/validacion/rendimiento/esquema-tenant-2026-12-17.md` y
  `permisos-iniciales-2026-12-17.md` en la misma carpeta para esquema y acceso.
- `docs/validacion/rendimiento/mapperly-registro-2026-12-17.md` para costes del registro.

### Primera entrega parcial de A, C y E, 21 de diciembre de 2026

HolosCoreOps local `5ca0fcd882f9ab293c4aab10023f6b16d818a812`, 2026-12-21T11:31:24-05:00,
árbol `1cfe2875de1bf45e5946ed0dd78b89462afe4031`. Referencia b2645d89.
El listado GetMyJobsAsync proyecta metadatos y disponibilidad en SQL. La descarga
mantiene controles y lectura del contenido. Se verificó la traducción con Npgsql
y se ejecutaron 32 pruebas de reportes. El contexto de traducción no abre conexión.

Para aislar el coste de devolver binarios, configurar HOLOS_BENCH_CONNECTION en
un entorno de laboratorio y ejecutar desde la raíz
`dotnet run --file benchmarks/report-list.cs -c Release`. El [ensayo](../benchmarks/report-list.cs)
crea una tabla temporal de 20 archivos sintéticos de 1 MiB. Windows, PostgreSQL
17 local, SDK 11.0.101 y Npgsql 10.0.3. Medias por consulta y asignaciones globales
del proceso de prueba, con orden invertido en la segunda tanda.

| Tanda | Contenido completo | Solo disponibilidad | Bytes completos / disponibilidad |
| --- | ---: | ---: | ---: |
| Primera pareja, una conexión compartida | 30,117 ms | 1,042 ms | 23 237 696 / 1 064 |
| 100 lecturas | 12,237 ms | 0,109 ms | 20 975 819 / 456 |
| 100 lecturas | 13,207 ms | 0,073 ms | 20 975 696 / 456 |

La primera pareja no representa dos arranques independientes. La variante SQL
aislada usa octet_length y excluye el coste de HTTP, DTO, EF, filtros y permisos.
Quedan pendientes tiempos HTTP en frío y caliente y RAM residente de API y Worker.

Angular difiere el registro de AG Grid hasta cargar la tabla analítica. Compilación
de producción anterior y actual, 7,36 a 6,27 MB iniciales y 994,44 a 748,51 kB de
transferencia estimada. Hay ediciones locales previas en angular.json y package.json
fuera del commit. Medir primera visita a reportes antes de atribuir mejora de latencia.
Se mantienen los avisos de compilación de estilos y dependencias. Chrome Headless
ejecutó tres pruebas de búsqueda, precisión, pie, filtros tipados y renderizado.
Se eligió provisionalmente 65vh para más de 500 filas sin paginar con altura automática.
Validar impresión y accesibilidad antes de generalizar ese umbral.

Desde HolosCoreOps ejecutar `dotnet test aspnet-core/test/HolosCoreOps.Tests --filter FullyQualifiedName~OnDemandReport`.
Desde angular ejecutar `pnpm exec ng build --configuration production --stats-json`
y `pnpm exec ng test --watch=false --browsers=ChromeHeadless --include=src/shared/components/holos-smart-table/*.spec.ts`.
Para revertir esta entrega aislada restaurar la proyección y el registro anteriores
mediante reversión del commit de integración. No requiere migración de datos.
Los demás frentes siguen abiertos.
