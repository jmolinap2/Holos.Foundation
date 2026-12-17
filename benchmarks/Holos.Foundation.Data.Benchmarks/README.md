# Datos por lotes en .NET 10 y PostgreSQL

Medición local en Windows x64, PostgreSQL 17.12 por TCP local, compilación Release.
Se usó el SDK 11.0.100 con destino net10.0. En cmd, configurar `HOLOS_TEST_POSTGRES`
con una conexión de pruebas que permita crear tablas temporales. Si se omite, solo
se ejecutan los casos en memoria.

## Comprobación de regresiones

En una máquina estable, registrar la referencia una vez y compararla con la candidata.
Usar el mismo entorno y la misma configuración de PostgreSQL para ambos comandos.

```bat
set DOTNET_TieredCompilation=0
dotnet run --project benchmarks/Holos.Foundation.Data.Benchmarks -c Release -- --record obj/baseline.json
dotnet run --project benchmarks/Holos.Foundation.Data.Benchmarks -c Release -- --check obj/baseline.json
```

El archivo se crea sin sobrescribir uno existente. La comprobación falla si cambia el
conjunto de escenarios o si una mediana supera su referencia en más del 25 % de tiempo
o 10 % de bytes. Estos márgenes son ejemplos locales, no condiciones de publicación
en runners compartidos. Las pruebas de la solución comprueban los límites de forma
determinista sin depender de la velocidad de la máquina.

En la verificación local del 17/12/2026 se registraron y compararon los seis casos.
Pasaron los seis. Update COPY pasó de 3,9546 a 4,1448 ms con 34.456 bytes en ambos pases.
Upsert COPY pasó de 4,1113 a 4,1384 ms con 34.584 bytes. Son repeticiones de la misma
versión para validar la guarda.

Para medir sin crear ni comparar archivos, ejecutar lo siguiente.

```bat
set DOTNET_TieredCompilation=0
dotnet run --project benchmarks/Holos.Foundation.Data.Benchmarks -c Release
```

## Resultados

| Caso | Antes (ms) | Después (ms) | Antes (bytes) | Después (bytes) |
| --- | ---: | ---: | ---: | ---: |
| 100.000 enteros, lotes de 500 | 0,7479 | 0,3724 | 411.368 | 411.336 |
| 100.000 enteros, lotes de 5.000 | 0,5960 | 0,2748 | 1.231.528 | 401.256 |
| Actualizar 500 importes distintos | 12,9772 | 4,1829 | 3.903.952 | 34.320 |
| Actualizar 250 e insertar 250 | 10,9414 | 4,1700 | 3.533.712 | 34.448 |

La referencia se midió antes de editar la implementación. En memoria se usó la versión
local 0.7.0-preview.1 de Data, que enumeraba el arreglo elemento por elemento y ampliaba
la lista desde un máximo inicial de 1.024. La versión nueva copia cada segmento a una
lista de capacidad exacta. Los lotes siguen siendo independientes. Para otras secuencias
se mantiene el recorrido incremental. La prueba suma todos los enteros y verifica el resultado.

En PostgreSQL la referencia carga las filas del inquilino con seguimiento, aplica los valores
y ejecuta un SaveChangesAsync. La alternativa comprueba la clave, crea una tabla temporal,
carga con COPY, actualiza o combina y elimina la tabla. Esas operaciones se incluyen en el
tiempo. La preparación, la apertura de la transacción, la verificación de todas las filas
y el rollback se excluyen en ambos casos. El catálogo es temporal y las filas caben en memoria.

Se descartan cuatro calentamientos por caso. Cada ejecución informa la mediana de 31 muestras
para arreglos y 11 para PostgreSQL. La columna posterior usa la mediana de tres ejecuciones
finales. En esas mismas ejecuciones la referencia EF se volvió a medir y dio 13,01–13,29 ms
para actualizar y 10,73–11,42 ms para combinar. Las operaciones masivas dieron 4,09–4,76 ms
y 4,17–4,28 ms respectivamente.

Los bytes son asignaciones administradas de todo el proceso entre dos lecturas de
`GC.GetTotalAllocatedBytes(true)`. Pueden incluir actividad de fondo y excluyen la memoria
nativa y del servidor. No miden RAM residente. Los resultados no predicen los tiempos de
migraciones, alta de inquilinos, tablas persistentes con triggers ni tráfico de red remoto.
