# Validación parcial de la cola ABP

Prueba local del 22 de diciembre de 2026 a las 00:02–00:08 UTC−5.
Foundation partía de `7b41785626d363a0c90ed2972d46f83ae86cb334`,
2026-12-21T18:17:30-05:00. HolosCoreOps partía de
`97340ec6f048adbcc56bca85a44697f62bfcf05a`,
2026-12-21T22:24:55-05:00. Ambos tenían cambios sin commit de esta
implementación. El artefacto se construyó antes del commit documental
`f4f1f9b7` de HolosCoreOps. La prueba no identifica una versión publicada.

Se inició PostgreSQL 15 en un contenedor temporal y se ejecutó el Migrator real
de Holos contra esa base, con datos y credenciales de laboratorio. El Worker
local existente y su base no se modificaron.

- El ejecutor Rust reclamó un trabajo ABP y lanzó el Worker C# en modo
  `--run-abp-job`. Se ejecutó `FetchExternalDocumentJob` para un
  pedido inexistente, con resultado correcto y sin llamadas al SRI.
- El mismo flujo con argumentos JSON inválidos produjo un reintento en la cola,
  conservó la fila y registró un intento. El registro se borró de la base temporal.
- El binario `holos-worker-lab` procesó otro trabajo de ese tipo y volvió a
  dejar la cola vacía. Se verificó por consulta en PostgreSQL.
- Las pruebas de la cola con otra base temporal cubrieron éxito, fallo,
  aplazamiento, pánico, cancelación y dos ejecutores Rust concurrentes.
- El puente de Holos tuvo dos pruebas unitarias de despacho y errores. El núcleo
  Rust y el puente tuvieron 11 pruebas correctas en Linux. La prueba de la cola
  PostgreSQL se ejecutó por separado y pasó.

Estos resultados no prueban facturación, entrega de documentos, alertas,
correos, reportes completos ni aislamiento entre bases dedicadas. No miden RAM
en condiciones equivalentes. El Worker Rust de laboratorio solo atiende los
tipos configurados y conserva procesos C# auxiliares para ejecutar los trabajos.
No debe activarse contra la cola del Worker ABP existente. El bloqueo de fila
solo coordina consumidores que lo respetan y una caída tras un efecto externo
puede provocar una repetición.

El modo de laboratorio exige `HOLOS_WORKER_LAB=1`, una conexión PostgreSQL
con `sslmode=disable`, la lista JSON de tipos permitidos y la ruta del
ensamblado administrado. Esta configuración no implementa TLS ni constituye
una opción para producción. Las credenciales no se guardaron en este documento.
