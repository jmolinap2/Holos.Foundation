# Libro mayor · ensayo aislado del 18 de diciembre de 2026

Prototipo inspirado en GetGeneralLedgerAsync de HolosCoreOps (0309ec38). No ejecuta el
endpoint ni cambia la aplicación. Desde la raíz en PowerShell 7.4 con .NET 10:

**Esta no es una medición de HolosCoreOps actual frente a una implementación candidata.**
El modelo, el proveedor y el contexto son sintéticos. Ambas variantes usan AsNoTracking,
mientras que el endpoint no lo indica explícitamente. Además, no se miden autorización,
filtros ABP, fechas reales, consulta de cuenta ni HTTP. La variante proyectada introduce
un orden por ID de línea que el código actual no garantiza. Los porcentajes obtenidos
no deben atribuirse al endpoint de HolosCoreOps.

```powershell
dotnet build benchmarks/Ledger -c Release
$PSNativeCommandUseErrorActionPreference = $true
$ErrorActionPreference = 'Stop'
foreach ($size in 10000,100000,1000000) {
 foreach ($variant in 'group','project','project','group') {
 dotnet benchmarks/Ledger/bin/Release/net10.0/Ledger.dll $variant $size
 }
}
```

SQLite en memoria, EF Core 10, un proceso por muestra. Cada asiento aporta 50 líneas.
Se excluyen una compañía y una cuenta ajenas. Se calienta con dos asientos, se mide
la consulta y la creación del informe con sus saldos, y después se verifica cada fila
contra una fórmula independiente. Ambas variantes usan AsNoTracking. Se omiten la
consulta inicial de cuenta, el transporte HTTP y la exportación.

- group carga cabeceras y líneas con Contains y agrupa en memoria.
- project proyecta directamente a la lista final y recorre esa lista para calcular saldos.
  Ordena por día, asiento e ID de línea. El original no garantiza este último orden.

## Muestras locales

Tiempo de pared y CPU en ms, asignaciones administradas acumuladas y pico residente
del proceso en MiB. El pico incluye SQLite, preparación y calentamiento. GC indica
colecciones de generaciones 0/1/2. SQL cuenta comandos EF completados durante el informe.

```text
modo    filas   ms      filas/s CPU     asignado pico  GC         SQL
group   10000   53.1    188254  62.5    7.47     75.0  1/1/0      2
project 10000   23.6    423580  15.6    3.63     68.8  0/0/0      1
project 10000   26.1    382683  31.2    3.63     68.6  0/0/0      1
group   10000   51.6    193898  46.9    7.47     74.8  1/1/0      2
group   100000  521.1   191887  531.2   320.09   95.8  52/2/1     2
project 100000  207.8   481238  218.8   35.60    86.3  5/2/1      1
project 100000  225.2   444098  234.4   35.60    86.7  5/2/1      1
group   100000  530.4   188544  578.1   320.09   95.5  52/2/1     2
group   1000000 14329.4 69787   14640.6 27911.73 286.6 4665/100/8 2
project 1000000 1863.5  536614  2125.0  351.73   238.6 59/18/4    1
project 1000000 1693.9  590366  1937.5  351.73   238.8 59/18/4    1
group   1000000 14460.0 69156   14703.1 27911.73 286.9 4665/100/8 2
```

Dos muestras por variante son exploratorias. Las asignaciones de group crecen de
forma desproporcionada. No se aisló la causa ni se comprobó la traducción de Contains
con Npgsql. No extrapolar a PostgreSQL ni interpretar asignaciones como RAM simultánea.

## Antes de trasladar la consulta

En HolosCoreOps, docs/validacion/contabilidad-consolidado-e2e-2026-11-04.md
documenta una reducción de SELECT que empeoró el P95. La evidencia de procesos masivos
del 16 de diciembre descarta una variante de exportación con resultados mixtos.
La proyección fiscal del 5 de noviembre no midió este endpoint.

Comparar en PostgreSQL aislado con los filtros de ABP y la API real. Definir el orden
contable de líneas repetidas y comprobar cada saldo deudor y acreedor, decimales,
fechas límite, asientos no publicados, bajas lógicas, permisos, tenants y compañías,
cuentas sin datos y orden de salida. Repetir con muestras suficientes para mediana y
P95, verificando el contenido de pantalla y exportaciones antes de adoptar el cambio.
