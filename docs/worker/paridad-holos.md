# Inventario inicial de paridad del Worker de Holos

## Estado de desarrollo

Foundation incorpora un host periódico en Rust con detención cooperativa,
aislamiento de fallos y estado por tarea. Con la característica opcional
`postgres`, incluye las consultas de latido y estado de la cola ABP. Las
consultas aceptan una conexión administrada por el llamador y preparan los
mensajes de alerta por trabajos abandonados, reintentos y cola detenida. El
envío de alertas todavía no está implementado. La ejecución de
trabajos ABP, los envíos y alertas, la selección de bases por inquilino y el
resto de los componentes siguen pendientes de migrar. Estas piezas no están
conectadas al Worker de Holos ni equivalen a un reemplazo.

La cola también tiene una lectura preliminar de trabajos vencidos con el orden
de prioridad, intentos y próxima ejecución que documenta ABP. La política de
reintentos reproduce los valores predeterminados de ABP 10.3 y admite ajustar
el intervalo, factor y tiempo máximo. El ejecutor experimental reclama una fila
con bloqueo PostgreSQL, invoca un callback y confirma su resultado o reintento.
La prueba aislada verifica que dos ejecutores Rust no reclamen la misma fila.
El Worker ABP actual no respeta esos bloqueos en su selección, así que ambos
no pueden consumir la misma cola. Una caída después de un efecto externo puede
repetir el trabajo y exige idempotencia. Los tipos se registran como nombres de
ensamblados .NET, por lo que ejecutar todas las extensiones requiere implementar
y verificar su despacho.

Hay un puente experimental que arranca Holos en modo de un solo trabajo y
despacha el tipo .NET registrado en la cola. El modo evita arrancar los timers y
el consumidor ABP dentro del proceso auxiliar. La prueba con una base temporal
ejecutó un trabajo fiscal sin datos y comprobó su reintento con argumentos
inválidos. No certifica los efectos fiscales ni los demás tipos de trabajo.
El binario `holos-worker-lab` está restringido a laboratorio, sin TLS, y no
es un reemplazo del proceso de Holos. La evidencia está en
[`validacion-cola-2026-12-22.md`](validacion-cola-2026-12-22.md).
Referencia del paquete instalado, commit
[`0957dc99`](https://github.com/aspnetboilerplate/aspnetboilerplate/blob/0957dc992b9176ff8653d0a2126fad56344381df/src/Abp/BackgroundJobs/BackgroundJobManager.cs).

El scheduler se prueba con `rustc --edition=2021 --test src/Holos.Worker/lib.rs`.
La prueba de PostgreSQL requiere una base temporal vacía y se ejecuta con
`HOLOS_WORKER_TEST_DATABASE=<conexion> cargo test --manifest-path src/Holos.Worker/Cargo.toml --features postgres -- --ignored`.
No publicar credenciales en los resultados. El llamador configura TLS y debe
proveer una conexión compatible con la base del host.

Revisión estática de HolosCoreOps en b14cc778, 21 de diciembre de 2026.
El prototipo Rust no cubre las funciones de esta lista. Cada adaptación necesita
pruebas con la versión vigente de Holos y PostgreSQL.

El módulo HolosCoreOpsWorkerModule inicia los componentes siguientes y habilita
la ejecución de trabajos ABP. La lista no agota necesariamente los trabajos
registrados por los módulos.

| Componente actual | Responsabilidad que conservar |
| --- | --- |
| ElectronicInvoicingRetryWorker | Recuperar documentos fiscales por inquilino, respetando la etapa y las reservas vencidas. |
| ElectronicDocumentDeliveryRetryWorker | Recuperar entregas y reservas de documentos. |
| OnDemandReportExecutionWorker | Procesar reportes, vencimientos, reintentos y límites por inquilino. |
| OnDemandReportWakeListener | Escuchar PostgreSQL, reconectar y recuperar avisos perdidos. |
| SubscriptionCycleWorker | Evaluar ciclos de suscripción en contexto Host. |
| OperationalMonitoringWorker | Mantener la supervisión operacional configurada. |
| SecurityMonitoringWorker | Mantener la detección y alertas de seguridad. |
| ClinicalFollowUpEmailWorker | Enviar seguimientos clínicos con contexto y consentimiento. |
| DemoPoolWorker | Mantener la reserva de demostraciones. |
| WorkerHeartbeat | Señalizar el estado y ciclos del proceso. |

El proceso configura DI, Identity, correo, acceso PostgreSQL, ejecución de trabajos
ABP y el endpoint /health/worker. Evita ejecutar seeds del Host en el arranque.
La paridad incluye configuración, apagado, observabilidad, permisos, formatos, TLS,
zonas horarias, parámetros, despliegue y compatibilidad de bases.

## Pruebas necesarias antes de sustituir

1. Ejecutar cada flujo con los mismos datos y comparar estados, archivos,
   notificaciones, correos y efectos externos mediante dobles controlados.
2. Crear tenants en bases independientes y probar el tenant inicial compartido.
   Verificar filtros, contextos y que un fallo no bloquee a otros inquilinos.
3. Interrumpir antes y después de confirmar, agotar reintentos, vencer reservas,
   perder y restablecer PostgreSQL, repetir avisos y reiniciar. Verificar que no
   se pierdan trabajos ni se dupliquen efectos fiscales o mensajes.
4. Validar carga concurrente, lentitud de SRI y correo, límites de memoria y
   conexiones, colas atrasadas, cancelación y estado de salud.
5. Comparar procesos y dependencias completos en Linux tras arranque y 30 minutos
   en reposo, y durante carga equivalente. Registrar RAM residente, CPU, conexiones,
   tiempos, errores y cola. Incluir PostgreSQL y cualquier proceso C# auxiliar.
6. Probar reversión sobre una copia de laboratorio y garantizar que ambos workers
   no ejecuten simultáneamente trabajos incompatibles.

Los criterios de aceptación son equivalencia funcional, recuperación y aislamiento
demostrados, sin pérdida de trabajos ni efectos duplicados, y una mejora repetible
del consumo conjunto. El tamaño de un coordinador vacío no demuestra paridad.
