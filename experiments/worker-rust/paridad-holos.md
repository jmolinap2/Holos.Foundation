# Inventario inicial de paridad del Worker de Holos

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
