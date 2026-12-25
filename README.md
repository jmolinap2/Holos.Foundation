# Holos.Foundation

El [plan general de rendimiento](docs/plan-rendimiento.md) reúne las decisiones,
dependencias, criterios de aceptación y pruebas pendientes de Foundation y HolosCoreOps.

Herramientas reutilizables para .NET 10 con paquetes independientes de datos, mapeo e integración con ASP.NET Boilerplate.

## Consumo en HolosCoreOps

Inventario de HolosCoreOps en `12b1cac5`. Para actualizarlo, contrastar las referencias de los
proyectos con `Directory.Packages.props` y los archivos `obj/project.assets.json` tras restaurar.

| Paquetes | Uso |
| --- | --- |
| Holos.Application, Holos.Domain y Holos.EntityFrameworkCore 0.8.1 | Bibliotecas .NET que el ERP referencia directamente. Estas versiones incorporan Holos.Data y Holos.EFCore 0.8.1 como dependencias transitivas del conjunto. |
| Holos.Mapping 0.10.3 | Generador precompilado para Windows y Linux x64. Se ejecuta durante la compilación. |
| Holos.PostgreSql 0.10.5-holos.1 | [Paquete de la bifurcación](forks/postgres/README.md) con las extensiones, Npgsql y el proveedor EF Core. |
| Holos.Worker 0.1.0 | Contador C++ para Linux x64 y alternativa administrada. |
| Holos.Reports.PostgreSql 0.1.0-preview.1 | Ejecutable Rust para CSV distribuido al Worker. El ERP condiciona su uso a Linux y a `HOLOS_RUST_SALES_ENABLED=1`. |

Holos.Reporting.RdlEngine se distribuye desde HolosReporting. Los fuentes y las pruebas de los
binarios nativos de Foundation se mantienen aquí para poder reconstruir y validar cada paquete.
La revisión `5a69a59` conserva el prototipo web, los experimentos de libro mayor y clientes
PostgreSQL y las guardas de Holos.Architecture. Las siguientes publicaciones de la solución
ya no generan ese paquete de guardas.

## Caja de herramientas

| Paquete | Herramientas | Cuándo usarlas |
| --- | --- | --- |
| `Holos.Data` | `VersionedSeedRunner`, `BulkSeedRunner` | Ordenar versiones y procesar lotes sin ORM. |
| `Holos.Data` | `MemoryDiagnostics`, `PerformanceRegressionGuard` | Medir tiempo y asignaciones, comparar medianas y presupuestos. |
| `Holos.EFCore` | `RelationalVersionedSeedStore`, `QueryPerformanceGuard` | Ejecutar seeds transaccionales y medir comandos de EF Core relacional. |
| `Holos.PostgreSql` | `PostgresCopy.ImportAsync`, `PostgresBulk.UpdateAsync`, `PostgresBulk.UpsertAsync` | Insertar, actualizar o combinar filas por clave primaria con Npgsql. |
| `Holos.PostgreSql` | `PostgresBulk.SynchronizeAsync`, `PostgresBulk.DeleteAsync` | Escribir diferencias o eliminar claves explícitas. |
| `Holos.PostgreSql` | `PostgresBulk.InsertArraysAsync`, `PostgresBulk.UpsertArraysAsync` | Insertar o combinar lotes en memoria con UNNEST y valores compartidos. |
| `Holos.PostgreSql` | `SchemaBootstrapper` experimental | Preparar migraciones reutilizables para bases nuevas y aisladas. |
| `Holos.Mapping` | Generador Rust de mapeos C# | Crear DTO, actualizar objetos y proyectar consultas sin reflexión por elemento. |
| `Holos.Domain` | `IMustHaveCompany`, `IMayHaveCompany`, `IRequestsCompany`, `IHasCode`, `ILocalizableException`, `LocalizableDomainException` | Contratos de ámbito, códigos y errores de negocio sin dependencia de idiomas. |
| `Holos.Application` | `CompanyCrudAppService`, `CodedCompanyCrudAppService`, `ICompanyAccessGuard`, `SequentialCodePolicy` | CRUD con autorización y filtro por compañía; códigos únicos y sugerencias. |
| `Holos.Application` | `LocalizableExceptionInterceptor`, traductor y opciones | Traducir errores de dominio en la frontera del AppService. |
| `Holos.Application` | `DisableCompanyFilter` | Consultas explícitas a compañías previamente autorizadas. |
| `Holos.EntityFrameworkCore` | `CompanyScope`, `ICompanyFilterContext`, registro del filtro | Aplicar el ámbito a consultas, inserciones y modificaciones. |
| `Holos.EntityFrameworkCore` | `ToPagedResultAsync`, `ToPagedProjectionAsync` | Paginar consultas ordenadas; mapear en memoria o proyectar columnas en SQL. |
| Data / EFCore | `VersionedSeedRunner`, `IVersionedSeedStore`, `RelationalVersionedSeedStore` | Ejecutar versiones de datos con un adaptador explícito de historial y transacciones. |

Los paquetes de integración con ABP requieren que la aplicación registre autorización,
contexto y localización. Los tres paquetes de datos funcionan sin ABP.

## Datos y diagnóstico

`Data.EFCore` incluye `Data` y permite elegir el proveedor relacional. Se prueba con SQLite
y PostgreSQL. El adaptador de historial debe implementar el bloqueo y aislamiento de cada
ámbito según el motor. Los contratos de seeds están en `Holos.Foundation.Data.Seeding` y
su almacén relacional en `Holos.Foundation.Data.EFCore.Seeding`.

Para medir una operación, crear una instancia del interceptor por ejecución y añadirla
al configurar un contexto dedicado. Evitar compartirla entre inquilinos o contextos agrupados.

```csharp
using Holos.Foundation.Data.EFCore.Diagnostics;

var guard = new QueryPerformanceGuard(TimeSpan.FromMilliseconds(100));
optionsBuilder.AddInterceptors(guard);
// Ejecutar el caso de uso con el contexto configurado.
var metrics = guard.Snapshot();
metrics.EnsureBudget(5); // Lanza si ya se ejecutaron más de cinco comandos.
```

Se cuentan comandos completados por EF, sin incluir COPY nativo ni el tiempo de lectura
posterior a la apertura del lector. Las repeticiones se estiman por hash del texto SQL,
sin guardar texto ni parámetros. Puede haber colisiones y repeticiones legítimas.
Tras 256 huellas distintas por defecto, `FingerprintLimitReached` indica que se omitieron
huellas nuevas. Los totales de comandos y tiempos siguen activos.

```csharp
using Holos.Foundation.Data.Seeding;

var processed = await BulkSeedRunner.RunAsync(rows, 500, WriteBatchAsync, cancellationToken);
```

`WriteBatchAsync` recibe una lista de solo lectura y un token. El ejecutor espera cada
lote antes de leer el siguiente y devuelve las filas entregadas. La aplicación controla
la transacción y el seguimiento de entidades. Para revertir todos los lotes juntos,
usar la misma transacción durante toda la versión. Para COPY directo, pasar la secuencia
completa a `ImportAsync` evita abrir una importación por lote.

Para una fuente `IAsyncEnumerable<T>`, usar `BulkSeedRunner.RunStreamAsync` con los
mismos argumentos. Espera al consumidor antes de leer el lote siguiente y libera el
enumerador al cancelar. Si la fuente mantiene un lector abierto, escribir con otra
conexión compatible con la transacción requerida.

### Mediciones y regresiones

```csharp
using Holos.Foundation.Data.Diagnostics;

var samples = new List<PerformanceSample>();
for (var i = 0; i < 11; i++)
    samples.Add(await MemoryDiagnostics.MeasureAsync(RunScenarioAsync));
var current = PerformanceRegressionGuard.Median(samples);
PerformanceRegressionGuard.EnsureWithin(current, baseline, timeTolerance: 0.25m, allocationTolerance: 0.10m);
```

Calentar antes de medir y restablecer el mismo estado en cada ejecución. `baseline`
es un `PerformanceSample` de referencia. Los márgenes son fracciones elegidas por
el llamador. Basta exceder uno para fallar. La medición incluye las asignaciones de
todo el proceso administrado, también las de otras tareas.
Ver [ejemplo reproducible con JSON](benchmarks/Holos.Foundation.Data.Benchmarks/README.md).

## Compañía activa

**Compañía activa implícita**, igual que ABP hace con el inquilino.

- Las entidades implementan `IMustHaveCompany` (`long CompanyId`) o `IMayHaveCompany` (`long? CompanyId`).
- Toda consulta se filtra por la compañía activa; no hace falta `Where(x => x.CompanyId == ...)`.
- Al insertar, `CompanyId` se completa con la compañía activa. Con el filtro activo, una compañía distinta se rechaza.
- Sin compañía activa y con el filtro activo, las consultas no devuelven filas (cierra por defecto).

### Uso

1. Registrar el filtro en `PreInitialize` del módulo: `Configuration.UnitOfWork.RegisterCompanyFilter();`
2. En el `DbContext`, implementar `ICompanyFilterContext` y delegar los filtros y conceptos de escritura en `CompanyScope`.
   Ejemplo compilado: `test/.../AbpIntegrationExample.cs`.
3. Aplicar también `CompanyScope.ApplyOnModified` en el punto de extensión de modificaciones
   de ABP para rechazar el traslado de filas entre compañías.
4. Revisar **cada contexto realmente usado por un repositorio**, incluidos repositorios explícitos.
   Declarar un `DbSet` en otro contexto no hace que ese repositorio adopte sus filtros.
5. Para una operación de una compañía, establecer su contexto desde una fuente autorizada y
   guardar antes de restaurarlo. En jobs, autorizar al solicitante antes de leer datos.
6. Para un consolidado: autorizar las compañías primero y desactivar solo el filtro de compañía
   durante la consulta, manteniendo el predicado explícito de tenant y compañías autorizadas:

```csharp
using (uow.Current.DisableCompanyFilter())
{
    rows = await repository.GetAll()
        .Where(x => x.TenantId == tenantId && authorizedCompanyIds.Contains(x.CompanyId))
        .ToListAsync(cancellationToken);
}
```

No usar `IgnoreQueryFilters()` como sustituto: puede quitar también aislamiento de tenant y
soft-delete. Desactivar el filtro no autoriza el acceso ni prepara un contexto de escritura.

## CRUD, códigos y auditoría

Derivar de `CompanyCrudAppService<TEntity, TDto, TKey, TList, TCreate, TUpdate>` e inyectar
repositorio e `ICompanyAccessGuard` en `base(repository, companyAccess)`. Las entidades implementan
`IMustHaveCompany`; los DTO con compañía solicitada implementan `IRequestsCompany`. El guard es
responsabilidad del producto: debe comprobar compañía activa y acceso del usuario.

Configurar `GetPermissionName`, `GetAllPermissionName`, `CreatePermissionName`, `UpdatePermissionName`
y `DeletePermissionName` según el contrato del producto. Usar `LoadEntityAsync` si se requieren
relaciones (`Include`), conservando el control previo de compañía. Una fila no visible produce
`EntityNotFoundException`; la aplicación comprueba su contrato HTTP mediante pruebas.

Usar `CodedCompanyCrudAppService` cuando entidad y DTO de entrada implementen `IHasCode`.
Definir `CodePrefix` y `DuplicateCodeMessageKey`; la clase concentra comprobación de duplicados
y `SuggestCodeAsync`. La base protege auditoría de creación al actualizar mediante su mapeador;
un override propio que no lo invoque debe conservar esa garantía.

La comprobación de unicidad por consulta no reemplaza un índice único ni resuelve por sí sola
dos inserciones simultáneas. Verificar además normalización y la política de códigos eliminados
del producto antes de adoptar la base.

## Errores localizados

```csharp
throw new LocalizableDomainException("ProductCodeAlreadyExists", code);
```

Registrar `LocalizableExceptionInterceptor.Register(iocManager, localizationSourceName)` antes
de registrar los AppServices. La aplicación proporciona todos los diccionarios y sus traducciones.
El interceptor transforma las excepciones que implementan `ILocalizableException` en
`UserFriendlyException`; no convierte una clave ausente en una traducción correcta.

## Mapeos para .NET 10

Instalar `Holos.Mapping` como referencia NuGet directa en el proyecto que declara
los mapas. Desde 0.10.0 incluye el generador para MSBuild Windows y Linux x64.
Solo el desarrollo del generador desde el repositorio requiere Rust y enlazador.
El paquete copia el ejecutable en `obj`. MSBuild agrupa los mapas pendientes de cada
proyecto en una sola ejecución del generador. Si los mapas y el generador siguen
vigentes y no falta ninguna salida, omite la generación.
Ver [distribución y compatibilidad](docs/madurez-distribucion.md).

Crear un archivo `Product.holosmap` por par de tipos. La primera línea indica el nombre
completo del mapper, los tipos y la operación. Las demás seleccionan los miembros permitidos.
En este ejemplo los tipos están en el mismo espacio de nombres que el mapper.

```text
Catalog.ProductMap Product -> ProductDto both
Id
Name
CategoryName = Category.Name
```

También se admite un formato YAML, que VS Code reconoce sin configuración y resalta con colores.
Usar la extensión `.holosmap.yml` (o `.holosmap.yaml`); es el mismo mapa y genera el mismo código.

```yaml
# Catalog/Product.holosmap.yml
mapper: Catalog.ProductMap
from: Product
to: ProductDto
mode: both        # create (predeterminado), update o both
members:
  - Id
  - CategoryName: Category.Name   # Destino: ruta del origen
```

Solo se aceptan las claves `mapper`, `from`, `to`, `mode` y la lista `members`. No es YAML completo:
el generador no usa dependencias y lee únicamente ese subconjunto. Cualquier otra clave falla la compilación.

Para copiar una lista anidada con el mapa de sus elementos, usar `Destino: Origen => Namespace.OtroMapa`
(en el formato de líneas, `Destino = Origen => Namespace.OtroMapa`). Se llama a `OtroMapa.Map` por cada elemento,
una lista de origen nula da una lista vacía y el destino debe aceptar `List<T>`. Un mapa con listas anidadas
no genera `Projection`, porque una consulta SQL no puede traducir la llamada al otro mapa.

```csharp
var dto = ProductMap.Map(product);
var batch = ProductMap.MapMany(productsArray);
var page = ProductMap.MapList(productsList);
ProductMap.MapListInto(nextProductsList, page);
ProductMap.MapInto(product, ref dto);
ProductMap.MapManyInto(productsArray, batch);
var query = authorizedProducts.Select(ProductMap.Projection);
```

- `create` es el valor predeterminado. Genera creación y proyección. Requiere un destino
  construible sin argumentos. `update` solo asigna sobre destinos existentes y admite
  entidades sin constructor público. `both` genera ambos grupos con la misma selección.
- Usar tipos públicos simples o con espacio de nombres completo. El compilador de C#
  valida miembros y conversiones. Las rutas intermedias deben existir y ser no nulas.
  No hay conversión recursiva de colecciones, resolución de ciclos ni lógica de negocio.
- Para reutilizar objetos, inicializar las posiciones del destino y usar buffers
  independientes. Los campos omitidos conservan su valor. Elegir explícitamente los
  campos editables y aplicar autorización y filtros antes de proyectar.
- `MapList` conserva el orden y los elementos nulos. Con `both`, `MapListInto` reutiliza
  los objetos por posición, crea los que faltan y recorta el sobrante. Usar una lista de
  trabajo privada con objetos independientes. No conservar referencias a resultados
  anteriores ni reutilizar datos sensibles entre usuarios. Evitar cambios estructurales
  en las listas durante el mapeo.

### Filtrar y reutilizar una lista en memoria

Con `both`, para reemplazar `ProductMap.MapListInto(products.Where(p => p.Active).ToList(), page)`
sin crear la lista intermedia, usar una lista de destino privada y reutilizarla entre llamadas.

```csharp
var page = new List<ProductDto>();
ProductMap.MapWhereInto(products, page, static p => p is { Active: true });
```

El predicado recibe cada elemento, incluidos los nulos. Los resultados conservan el orden
y reutilizan objetos por posición de salida, no por clave. Se recorta el sobrante incluso
cuando nada coincide. Usar listas independientes y no modificarlas desde el predicado.
Para consultas EF, aplicar `Where` y `Select(ProductMap.Projection)` antes de materializar.

### Convivencia con HolosCoreOps

En proyectos que ya usan Riok.Mapperly 4.3.1, habilitar el adaptador en el proyecto consumidor.

```xml
<PropertyGroup>
  <HolosMapperlyBridge>true</HolosMapperlyBridge>
  <HolosMapperlyLists>true</HolosMapperlyLists>
</PropertyGroup>
```

Se genera una clase adicional con `[Mapper]` y métodos de objeto compatibles con
`MapperlyMappingRegistry`. Para actualizar, el destino del adaptador debe ser una clase.
Registrar cada par y operación una sola vez. Al migrar, retirar el método equivalente
del mapper anterior para evitar duplicados. Usar `ProductMap.Projection` directamente
para consultas. La opción no modifica `IObjectMapper.ProjectTo`.

`HolosMapperlyLists` es opcional. Activa el registro directo de `List<TOrigen>` a
`List<TDestino>` para que Holos resuelva una sola llamada por lote. Omitir esta
propiedad si ya existe un mapa explícito para esas listas.

### Validación y rendimiento

Desde la raíz, con Rust disponible, ejecutar los proyectos independientes del generador.

```sh
dotnet test test/Holos.Foundation.Mapping.Tests
dotnet run -c Release --project benchmarks/Holos.Foundation.Mapping.Benchmarks
```

BenchmarkDotNet compara arreglos y listas de 1 000 productos de cuatro campos, creando
destinos o reutilizando instancias ya preparadas. Para incluir el registro de Holos,
definir la variable de entorno `HolosRegistrySource` con la ruta absoluta de
`MapperlyMappingRegistry.cs` antes de compilar el benchmark. Se compara el registro
por elemento con los métodos de listas generados por ambas herramientas. La medición
excluye arranque, compilación, resolución de servicios de ABP y consultas SQL.

## Cargas masivas PostgreSQL

`Holos.PostgreSql` permite insertar filas con COPY binario mediante la
conexión PostgreSQL del `DbContext`. El delegado escribe las columnas en el orden
indicado y especifica sus tipos PostgreSQL.

```csharp
var cantidad = await PostgresCopy.ImportAsync(
    db, "public", "Productos", ["CompanyId", "Nombre"], productos,
    async (writer, producto, ct) =>
    {
        await writer.WriteAsync(companiaAutorizadaId, NpgsqlDbType.Bigint, ct);
        await writer.WriteAsync(producto.Nombre, NpgsqlDbType.Text, ct);
    }, cancellationToken);
```

El llamador debe autorizar la compañía y el tenant, validar cada fila y completar
los campos de auditoría y las reglas de dominio. COPY no ejecuta los interceptores
de EF, los filtros de consulta ni el seguimiento de entidades. La base sí aplica
sus restricciones y triggers. El método participa en la transacción activa de la
conexión. Sin transacción explícita, COPY se confirma al finalizar correctamente.
Una excepción o cancelación antes de completar cancela la importación.

La carga puede afectar entidades ya rastreadas por el contexto. Gestionar su
actualización o usar un contexto apropiado. El método recibe datos en memoria o
mediante `IEnumerable` síncrono y no realiza upsert. Comparar con EF en el
escenario real antes de atribuirle una mejora concreta.

Las pruebas de integración necesitan una base PostgreSQL aislada en la variable
`HOLOS_TEST_POSTGRES`. Usar un servidor de laboratorio con permisos para tablas temporales
y para crear y eliminar bases desechables propias en las pruebas de esquema.

```sh
dotnet test test/Holos.Foundation.PostgreSql.Tests -c Release --logger "console;verbosity=detailed"
```

La comparación inserta 500 filas de catálogo con una clave compuesta y un importe decimal.
Alterna el orden de las tres estrategias, descarta el calentamiento e informa la mediana de
seis ejecuciones. Verifica cada fila y revierte la transacción fuera del tiempo medido.
No incluye migraciones, confirmación ni el alta completa de un inquilino. Las pruebas
concurrentes usan tablas temporales independientes y no certifican los filtros de ABP.

### Actualizaciones y upsert en PostgreSQL

Para lotes acotados en memoria, `UpsertArraysAsync` valida la clave primaria completa y
usa `INSERT ... SELECT unnest(...) ON CONFLICT DO UPDATE` dentro de la transacción de EF.
Cada clave debe aparecer una sola vez en el lote. Los arrays deben tener la misma longitud.
Las constantes se envían una sola vez. Para flujos grandes, COPY permite consumir filas
sin materializar todas las columnas. Ambas rutas omiten filtros, auditoría y eventos de EF.

```csharp
// using Column = Holos.Foundation.Data.PostgreSql.PostgresBulk.Column;
await using var tx = await db.Database.BeginTransactionAsync(ct);
await PostgresBulk.UpsertArraysAsync(db, "public", "Catalog",
    [Column.Constant("TenantId", NpgsqlDbType.Integer, tenantId),
     Column.Constant("CompanyId", NpgsqlDbType.Bigint, companyId),
     Column.Values("Code", NpgsqlDbType.Integer, codes)],
    [Column.Values("Amount", NpgsqlDbType.Numeric, amounts)], ct);
await tx.CommitAsync(ct);
```

`InsertArraysAsync` recibe una sola lista de columnas y permite omitir la clave generada.
Propaga los conflictos de unicidad. Usar un esquema explícito, o `null` solo con un
`search_path` de confianza. Para COPY con tabla temporal se usa el delegado siguiente.

Usar un contexto dedicado y filas ya autorizadas. La transacción explícita pertenece al
llamador. El delegado escribe primero las claves y luego los valores, en el orden indicado.

```csharp
await using var tx = await db.Database.BeginTransactionAsync(ct);
var affected = await PostgresBulk.UpsertAsync(db, "public", "Catalog",
    ["TenantId", "CompanyId", "Code"], ["Amount"], rows, WriteEntry, ct);
await tx.CommitAsync(ct);
```

`UpdateAsync` tiene la misma firma y omite claves inexistentes. Cada operación comprueba
la clave primaria completa, copia a una tabla temporal de la sesión y ejecuta la escritura
en conjunto. Requiere permiso para tablas temporales. Las claves duplicadas fallan.
También con esa firma, `SynchronizeAsync` inserta filas nuevas y solo actualiza valores
distintos según `IS DISTINCT FROM`. Preserva las filas ausentes. `DeleteAsync` omite
el argumento de valores y el delegado escribe únicamente las claves. Es borrado físico,
incompatible con flujos que requieren borrado lógico o auditoría de ABP.
Ante un error, revertir la transacción. No se crea ni se clona ninguna base de datos.

Estas llamadas directas omiten los filtros, el seguimiento, los tokens de concurrencia
y los interceptores de EF. La clave completa evita coincidencias parciales, pero no
autoriza las filas. Si la clave no incluye el inquilino, la aplicación debe verificar
la propiedad de cada registro antes de escribir. Usar identificadores de confianza.
Para inserciones nuevas sin conflictos, preferir COPY directo.

Ver [mediciones, límites y ejecución del benchmark](benchmarks/Holos.Foundation.Data.Benchmarks/README.md).

### Esquemas nuevos en PostgreSQL (experimental)

```csharp
var plan = SchemaBootstrapper.Prepare(referenceContext);
await plan.CreateAsync(newDatabaseContext, cancellationToken);
```

Reutilizar el plan únicamente con el mismo modelo, migraciones y configuración en
contextos cerrados y dedicados. Cada destino debe ser una base inexistente. El plan
admite migraciones de confianza compatibles con una sola transacción y sin callbacks
de seed. Un fallo puede dejar la base vacía. Para bases existentes usar el migrador
habitual. Consultar [ensayo de 86 migraciones y limitaciones](benchmarks/Holos.Foundation.Schema.Benchmarks/README.md)
antes de considerar su integración.

Para trasladar la preparación al proceso de publicación, guardar `plan.Export()` junto
a los binarios y usar `SchemaBootstrapper.LoadTrusted(context, bytes)` en ejecución.
El artefacto contiene SQL ejecutable. Distribuirlo con los mismos controles de acceso
que las DLL y exclusivamente desde una compilación de confianza. El checksum detecta
corrupción accidental y se comprueban las identidades de los módulos. No es una firma.
Regenerarlo con cada publicación y mantener idéntica la configuración del modelo.

## Paginación

El [plan técnico de API y grids](docs/plan-api-grids.md) define el contrato propuesto,
las pruebas de aislamiento y cómo comparar consumo y rendimiento antes de extenderlo.

Partir de una consulta **ya filtrada, autorizada y ordenada de forma determinista**, preferiblemente
con Id como desempate. `ToPagedResultAsync` recibe un delegado de mapeo y materializa entidades;
`ToPagedProjectionAsync` recibe una expresión traducible a SQL. Ambos leen sin seguimiento.
No sustituir mapeos calculados o relaciones sin verificar campos, orden, totales y JSON resultante.

## Seeds versionados

En `Holos.Data`, cuando una versión depende de otras, declarar las relaciones por Id
antes de iniciar la primera transacción.

```csharp
var runner = VersionedSeedRunner<int, DbContext>.WithDependencies(
    store, steps, [("usuarios.v1", "roles.v1"), ("roles.v1", "permisos.v1")]);
await runner.RunAsync(tenantId, cancellationToken);
```

El plan rechaza ciclos y referencias desconocidas. Cada paso confirmado conserva su
propio historial aunque falle uno posterior. Declarar toda precedencia necesaria,
incluida la de pasos independientes que antes dependían del orden de la lista.
El adaptador de almacenamiento sigue controlando el bloqueo por ámbito y la transacción.

Ver [contrato, transacciones y límites del ejecutor](src/Holos.Foundation.EntityFrameworkCore/Seeding/README.md).
Foundation no decide qué campos puede editar un usuario ni qué catálogo pertenece al sistema.
Esa política vive en el dominio del producto y debe aplicarse también a la API.

Para catálogos: congelar las entradas de versiones publicadas, usar un SeedId nuevo para ampliaciones,
preservar valores personalizados y eliminados, y guardar acción e historial juntos. Crear un catálogo
ausente, añadir ítems y corregir datos obligatorios son operaciones distintas. No reutilizar un upsert
completo para distribuir ítems nuevos si puede sobrescribir personalizaciones.

### Estado

- Los ejemplos y tests están en [el proyecto de pruebas](test/Holos.Foundation.EntityFrameworkCore.Tests).
- El ejemplo de `AbpDbContext` comprueba firmas por compilación; no debe confundirse con un E2E.
- Hay pruebas relacionales SQLite de seeds y concurrencia. No certifican un adaptador PostgreSQL
  ni la integración transaccional del aprovisionamiento de un producto.
- Ejecutar `dotnet test Holos.Foundation.sln --no-restore` para validar el estado local. Los resultados
  históricos no certifican una compilación, configuración o versión de paquete distinta.
