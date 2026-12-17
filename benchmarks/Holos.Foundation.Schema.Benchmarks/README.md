# Creación de un esquema nuevo con PostgreSQL

Laboratorio del 17 de diciembre de 2026. Holos.Foundation expone un plan experimental
en `Holos.Foundation.Data.PostgreSql`. Este proyecto opcional usa el contexto real de
HolosCoreOps en develop, revisión `7b4c32b7` con cambios de trabajo locales. El directorio
de migraciones no tenía cambios. La aplicación y el migrador siguen su flujo habitual.
El proyecto de medición queda fuera de la solución para que el consumidor de Foundation
pueda compilar sin el repositorio de Holos ni .NET 11.

## Repetición

Usar el SDK 11, PostgreSQL local aislado y la variable `HOLOS_TEST_POSTGRES` configurada
con un usuario de laboratorio que pueda crear bases y conectarse a postgres. Por defecto
HolosCoreOps y Holos.Foundation son hermanos. Si hace falta, definir la variable de entorno
`HolosRoot` con la ruta absoluta de HolosCoreOps. Desde Holos.Foundation ejecutar

```sh
dotnet restore benchmarks/Holos.Foundation.Schema.Benchmarks --disable-parallel
dotnet run -c Release --no-restore --project benchmarks/Holos.Foundation.Schema.Benchmarks -- --disposable
```

El comando exige host local y confirmación por argumento. Crea doce bases con nombres
aleatorios `holos_probe_*` una por vez y elimina solo esas bases en finally. No usar en
servidores compartidos. No necesita una base maestra de la aplicación. Las pruebas de
integración de Foundation usan bases `schema_test_*` igualmente desechables.

## Evidencia

### Una sola base por proceso con el artefacto de 0.7.0

Generar el archivo en un proceso separado y ejecutar una sola operación en cada
proceso nuevo. Tras compilar en Release y configurar la conexión aislada como arriba,
ejecutar desde `benchmarks/Holos.Foundation.Schema.Benchmarks/bin/Release/net11.0`

```sh
dotnet Holos.Foundation.Schema.Benchmarks.dll --disposable prepare
dotnet Holos.Foundation.Schema.Benchmarks.dll --disposable ef
dotnet Holos.Foundation.Schema.Benchmarks.dll --disposable plan
```

Se alternó EF, plan, plan, EF, EF, plan. El intervalo empieza antes de construir
el contexto e incluye leer y validar el archivo en la variante plan. Excluye iniciar
el proceso, generar el artefacto, comparar el resultado y eliminar la base.

| Camino | Tiempos (ms) | Bytes administrados asignados |
| --- | --- | --- |
| EF | 11058,98 / 11154,36 / 11752,19 | 1052679512 / 1052690768 / 1052921888 |
| Plan publicado | 3367,80 / 3546,83 / 3593,43 | 169424096 / 169231104 / 169275256 |

Las seis bases dieron la misma huella de 6.336 entradas
`1C4B026363FF10E190CDE15C2C7D17EDDE2456A746121F215FD27EA5111412BB`.
En este caso de una sola alta, la mediana de tiempo bajó un 68,2 % y las asignaciones
un 83,9 %. PostgreSQL permaneció encendido. No se midió el pico de RAM ni el alta HTTP.

### Plan generado en el mismo proceso y reutilizado

Windows x64, PostgreSQL 17.12, .NET 11 Release, EF Core 10.0.5, Npgsql EF 10.0.3,
pool desactivado. En la referencia previa independiente, el test local de Holos
`TenantDatabasePerformanceTests.MeasureDatabase` registró 4.341 ms de calentamiento
y luego 3.983, 3.511, 3.659, 3.562 y 3.782 ms con EF. La comparación siguiente usa
ambos caminos dentro del mismo ejecutable y alterna el orden. El primer par se descarta.

| Ronda | Primero | EF ms | Plan ms | EF bytes | Plan bytes |
| --- | --- | ---: | ---: | ---: | ---: |
| 0 | EF | 6322,14 | 3386,13 | 841914328 | 1878360 |
| 1 | Plan | 5333,51 | 3247,73 | 830713240 | 1825960 |
| 2 | EF | 5512,19 | 2014,34 | 830172776 | 1838048 |
| 3 | Plan | 3950,88 | 1886,42 | 830433368 | 1821480 |
| 4 | EF | 3914,07 | 2023,30 | 829260080 | 1835384 |
| 5 | Plan | 3843,43 | 1933,11 | 829516264 | 1814472 |
| Mediana sin calentamiento | | 3950,88 | 2014,34 | 830172776 | 1825960 |

Generar y comprobar el plan de 319.117 caracteres costó 8,813 s y 1.042.762.928 bytes
asignados una vez. La reducción por base con el plan disponible fue del 49,0 % en tiempo
y 99,78 % en asignaciones administradas. No se midieron RAM residente, memoria nativa
ni memoria del servidor. Con estas medianas y el mismo plan en memoria, el coste inicial
se amortizaría hacia la quinta base (8,813 / 1,937). Es una estimación sensible a la carga
y al calentamiento. Para un alta aislada, generar el plan bajo demanda resulta más lento.

El intervalo incluye comprobar y crear la base, ejecutar DDL y escribir el historial.
El plan además verifica el historial antes del commit. Fuera del cronómetro se comparan
las 86 migraciones aplicadas y 6.336 entradas en cada base frente al primer resultado EF.
Se comparan tablas, columnas, defaults, restricciones, índices, secuencias, vistas,
triggers, funciones y huellas de contenido por tabla, incluido el historial. Las doce
comparaciones coincidieron. No certifica equivalencia de privilegios, políticas RLS,
valores corrientes de secuencias ni de efectos externos. No incluye el endpoint de alta,
roles administrativos, permisos, seeds de negocio ni la unidad de trabajo de ABP.

## Decisiones y límites

- El primer prototipo con GenerateScript falló con SQLSTATE 42601. La operación SQL de
  `20261125051049_DentalTreatmentBillingSeparation` carece de delimitador final y se
  concatenó con la siguiente inserción del historial. Se preservaron las migraciones
  publicadas. El plan usa el generador del proveedor por operación y delimita cada
  comando en una línea independiente. Hay una prueba con comentario final.
- Preparar una vez por modelo, ensamblado, configuración y versión de proveedor idénticos.
  Se rechazan modelos pendientes cuando hay snapshot, operaciones que suprimen la
  transacción, contextos incompatibles, transacciones ambientales y bases existentes.
  Solo usar migraciones de confianza compatibles con una transacción y sin instrucciones
  propias de commit. No ejecuta callbacks de seeding del migrador.
- La creación de la base queda fuera de la transacción de esquema. Ante un fallo, el
  DDL y el historial se revierten juntos. La base puede quedar vacía. La biblioteca
  no la elimina ni vuelve a aplicar automáticamente el plan.
- Mantener EF para instalaciones existentes. Antes de integrar en Holos hay que validar
  el aprovisionamiento completo, roles y permisos reales, recuperación tras interrupciones,
  coste de preparar el plan por proceso y concurrencia entre instancias.
- Se revisaron AGENTS.md de Holos, el catálogo de parámetros y los documentos de validación
  sobre aprovisionamiento (09/11), aplicación de migraciones (04/11), seeds versionados
  (17/11) y permisos iniciales (17/12). Se mantuvieron el orden del migrador y los
  contratos de historial, bloqueo, valores publicados y transacción del llamador.
  No se habilitó ejecución paralela de migraciones ni de los seeds del alta.

## Verificaciones de la entrega local 0.7.0-preview.3

| Ejecución en Release | Resultado |
| --- | --- |
| Solución Holos.Foundation | 55 de 55 |
| Integración PostgreSQL | 14 de 14 |
| Mismas pruebas PostgreSQL desde un consumidor de los NuGet locales | 14 de 14, repetición |
| Regresiones seleccionadas en HolosCoreOps con sus dependencias actuales | 44 de 44 |

La referencia de Holos sigue usando los paquetes instalados por el producto. La prueba
que combina el contexto real y el plan nuevo es el benchmark anterior. Para repetir las
guardas, definir `HOLOS_TEST_POSTGRES` en un servidor desechable y ejecutar desde Foundation

```sh
dotnet test Holos.Foundation.sln -c Release
dotnet test test/Holos.Foundation.PostgreSql.Tests -c Release
dotnet test ../HolosCoreOps/aspnet-core/test/HolosCoreOps.Tests -c Release --filter "AdminPermissionSeedTests|MasterDataImportTests|TenantRoleAndUserBuilderTests|TenantVersioningPostgresTests|SeededAccountCodesTests|PublishedSeedImmutabilityTests"
```

Las pruebas de PostgreSQL comprueban la negativa a reutilizar una base existente,
la cancelación previa, la negativa a ejecutar una operación sin transacción y un fallo
por clave duplicada. Tras el fallo se comprueba desde una conexión nueva que no existen
la tabla de prueba ni la de historial. También se verifica que sincronizar dos veces
afecta cero filas en el segundo pase y que eliminar una clave preserva la de otro tenant.
La suite de Holos conserva la cobertura previa de permisos, códigos de cuenta,
importaciones, concurrencia y versiones publicadas. No se ejecutó el alta completa por HTTP.
