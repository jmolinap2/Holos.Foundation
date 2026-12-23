# Bifurcación PostgreSQL de Holos

Holos construye una variante de Npgsql y de su proveedor de Entity Framework Core a partir de las revisiones oficiales v10.0.3. Ambas licencias permiten usar, modificar y distribuir el código conservando sus avisos. El paquete incluye los textos completos correspondientes.

El controlador se obtiene del commit `d3768398c17877b3a916c3c4d87e8e11698991fc` y el proveedor del commit `5e912bf071068a44e5abbdab497b313ba99d3ee1`. El script comprueba ambas revisiones y aplica los cambios sobre copias temporales. Se mantiene la identidad de los ensamblados para compatibilidad. El paquete incorpora además las extensiones PostgreSQL de Holos.

Los cambios evitan analizar SQL sin parámetros cuando no contiene caracteres que requieran el análisis, y reducen asignaciones al comprobar palabras reservadas ASCII. Las consultas con parámetros, separadores o identificadores Unicode mantienen el tratamiento original.

Para construir el paquete se necesita Git, Node.js, el SDK .NET 10 y acceso a GitHub y a las fuentes de NuGet configuradas.

```cmd
node forks\postgres\build.mjs
```

El comando muestra la carpeta local que contiene `Holos.PostgreSql.Stack.10.0.3-holos.1.nupkg`. Para probarlo en HolosCoreOps se copia el paquete a `aspnet-core/.holos-pg/` y se establece la variable de entorno `HolosPostgresFork=true` durante la restauración y compilación. Sin esa variable se usa el proveedor oficial. No se deben combinar el paquete del fork y los paquetes oficiales Npgsql en el mismo grafo de dependencias.

La comprobación de rendimiento está en `check`. Requiere una base PostgreSQL desechable en 127.0.0.1 mediante la variable `HOLOS_TEST_POSTGRES`. Compara la versión oficial y la bifurcación por separado. Las pruebas de esquema y aprovisionamiento están en los proyectos de validación de Holos.

Al actualizar Npgsql hay que revisar las licencias y cambios de ambas dependencias, fijar y verificar los nuevos commits, adaptar los parches, incrementar la versión del paquete y volver a ejecutar las pruebas de compatibilidad y rendimiento. Nunca se debe reutilizar una versión publicada con contenido distinto. Es necesario vigilar e incorporar las correcciones de seguridad de los proyectos originales.
