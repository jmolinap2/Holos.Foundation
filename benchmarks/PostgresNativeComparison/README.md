# Comparación en caliente con PostgreSQL

## Escritura directa con parámetros binarios

Desde esta carpeta con Python 3 y Docker en modo Linux, ejecutar cada escenario
por separado. La imagen se construye con los SDK públicos de Rust y .NET.

```shell
docker build -t holos-postgres-compare .
py run.py
py run.py --persistent
py run.py --verify
py correctness.py
```

El script inicia un PostgreSQL 15 aislado y un contenedor para los clientes.
El segundo comando de Python usa tablas ordinarias en esquemas de prueba del
servidor desechable. Ambos comandos ejecutan tres procesos por combinación
con ocho calentamientos y treinta operaciones medidas en cada proceso.

* `copy` carga texto en una tabla temporal con índice y ejecuta el upsert original.
* `direct` envía tres arreglos binarios y usa `UNNEST` con `ON CONFLICT`.
* `merge` envía los mismos arreglos con `UNNEST` y ejecuta `MERGE`.

Las dos variantes directas reutilizan buffers y una sentencia preparada por
conexión. La medición incluye llenar los arreglos desde las filas, la llamada
nativa cuando corresponde, la transferencia y la ejecución SQL. Cada lote
encuentra la mitad de sus claves con un importe distinto e inserta el resto.
La preparación del catálogo, la validación de todos los valores y el muestreo
de memoria quedan fuera del cronómetro.

El resumen informa las medianas entre procesos de la latencia mediana y el
p95 en ms, la RAM residente en caliente y el pico del cliente en MiB.
La RAM en caliente se muestrea después de cada validación. Incluye .NET y
las bibliotecas cargadas en el proceso. PostgreSQL corre en otro contenedor.
Los bytes de GC excluyen las asignaciones nativas.

En una tabla temporal con 5000 filas, las medianas de `copy`, `direct` y
`merge` fueron 51,56 / 56,27 / 8,72 ms en C#, 54,48 / 48,73 / 7,57 ms
en C++ y 54,07 / 48,05 / 7,66 ms en Rust.

Resultados con tabla persistente el 23 de diciembre de 2026. Los tiempos son
milisegundos por lote y la memoria corresponde al proceso cliente con MERGE.

| Filas | Cliente | COPY | Directo | MERGE | p95 MERGE | RAM caliente (MiB) | Pico (MiB) |
| ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 500 | C# | 7,799 | 7,226 | 2,171 | 2,846 | 61,69 | 61,91 |
| 500 | C++ | 7,818 | 6,845 | 1,968 | 2,714 | 40,58 | 42,44 |
| 500 | Rust | 7,772 | 6,802 | 1,991 | 2,899 | 40,69 | 42,66 |
| 5000 | C# | 64,385 | 74,687 | 11,993 | 26,337 | 64,75 | 65,62 |
| 5000 | C++ | 76,379 | 61,384 | 11,315 | 23,422 | 43,97 | 44,41 |
| 5000 | Rust | 73,220 | 63,481 | 11,495 | 26,192 | 43,09 | 44,19 |

Esta prueba tiene un solo escritor y claves únicas en la entrada. Cuando otra
transacción inserta la misma clave, PostgreSQL 15 puede devolver un error de
unicidad con `MERGE`. El caso con `ON CONFLICT` conserva la resolución del
conflicto de inserción. Ver [aislamiento de transacciones](https://www.postgresql.org/docs/15/transaction-iso.html).

La prueba `correctness.py` usa PostgreSQL 15 con dos sesiones independientes.
Una transacción inserta una clave y la mantiene sin confirmar mientras otra
intenta escribirla. El caso `MERGE` terminó con violación de unicidad y
`ON CONFLICT` esperó y confirmó la actualización. Una entrada con claves
repetidas falló sin dejar filas parciales. También se verificó rollback.
`run.py --verify` ejecuta el prototipo Rust, C++ y C# con ambos métodos y
comprueba que rollback elimina todas las filas y que commit conserva los datos.

La comparación de tiempos usa un esquema de tres enteros. Los parámetros se
preparan una vez por conexión y las tablas temporales de COPY permanecen durante
la prueba. PostgresBulk, en cambio, valida la clave real y crea y elimina la
tabla temporal dentro de cada operación. Por ello las cifras no miden directamente
el rendimiento de PostgresBulk ni la integración de sus transacciones EF.
Los prototipos usan su propia conexión libpq y no comparten la conexión ni la
transacción Npgsql del contexto de Holos.

## Referencia inicial con COPY de texto

El 23 de diciembre de 2026 se comparó Npgsql 10.0.3 con dos prototipos que
utilizan libpq para comunicarse directamente con PostgreSQL. Los prototipos
están escritos en C++ y Rust y se invocan desde .NET mediante P/Invoke.

Cada proceso abre su propia conexión y crea tablas temporales. Fuera del
cronómetro se prepara el catálogo con la mitad de las filas. La medición incluye
la serialización, la llamada nativa cuando aplica, COPY por la conexión propia y
un INSERT ON CONFLICT que actualiza la mitad e inserta la otra mitad. Después se
comprueba cada clave y valor. Hay ocho iteraciones de calentamiento y treinta
medidas por proceso.

Mediciones en contenedores Linux x64 con .NET 11.0.1 y PostgreSQL 15.17. Cada
cifra central es la mediana de tres procesos independientes. El orden se alternó.
La RAM es la mediana del pico de memoria residente del proceso .NET, incluida
la memoria nativa, y excluye el servidor PostgreSQL.

| Filas | Implementación | Tiempo mediano (ms) | Medianas de cada proceso (ms) | Pico de RAM (MiB) |
| ---: | --- | ---: | --- | ---: |
| 500 | C# y Npgsql | 7,014 | 7,175; 7,014; 6,937 | 60,8 |
| 500 | C++ y libpq | 6,795 | 6,942; 6,787; 6,795 | 39,6 |
| 500 | Rust y libpq | 6,176 | 7,404; 6,176; 6,045 | 39,8 |
| 5000 | C# y Npgsql | 53,616 | 52,991; 53,616; 59,396 | 71,4 |
| 5000 | C++ y libpq | 57,370 | 57,336; 63,674; 57,370 | 41,8 |
| 5000 | Rust y libpq | 56,652 | 56,652; 57,616; 56,077 | 42,2 |

Las diferencias de tiempo son pequeñas frente a la variación entre procesos.
La comparación mide COPY de texto para un modelo sintético con tres enteros.
Npgsql usa StringBuilder y TextWriter. Los prototipos nativos usan cadenas UTF-8
y libpq. Las asignaciones administradas mostradas por el programa no incluyen
asignaciones nativas. El pico incluye la carga de .NET y Npgsql cuando se usa.

Los prototipos son clientes especializados para esta operación. No implementan
traducción LINQ, seguimiento de entidades, migraciones ni el contrato completo
de un proveedor EF Core. No reemplazan PostgresBulk, que valida la clave primaria
real y maneja transacciones del contexto. Las cifras no representan peticiones
completas de Holos ni condiciones de red de producción.

Para repetirlo, construir el Dockerfile de esta carpeta y compilar dentro de la
imagen `native.cpp` con `g++ -std=c++20 -O3 -shared -fPIC -I/usr/include/postgresql native.cpp -lpq -o libcppnative.so`
y `native.rs` con `rustc -O --crate-type cdylib native.rs -o librustnative.so`.
Compilar el proyecto .NET en Release. Apuntar `BENCH_POSTGRES` y `BENCH_LIBPQ`
a la misma base PostgreSQL aislada y `LD_LIBRARY_PATH` a esta carpeta. Ejecutar
el programa con `csharp`, `cpp` o `rust` y el número de filas como argumentos.
