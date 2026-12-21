# Experimento de coordinador Rust

Prototipo de laboratorio que agrupa señales de trabajo. No consulta bases,
no ejecuta trabajos y no está integrado en Holos. Compilar con
`rustc -O experiments/worker-rust/main.rs -o worker-rust`.

El proceso acepta líneas `wake`, `done` y `quit` por stdin. Escribe
`scan` cuando se debe ejecutar una pasada. Los avisos durante una pasada
provocan una pasada adicional después de `done`. El intervalo de inactividad
en segundos es el primer argumento, por defecto 60.

La implementación actual de Holos ya coordina las señales y utiliza NOTIFY
con una pasada periódica de respaldo. Este proceso por sí solo no reemplaza
ese flujo. Para evaluar su utilidad hay que medir el Worker original y el
conjunto de ambos procesos con iguales trabajos, tiempos de espera y errores.
El aislamiento por inquilino, la reconexión y la recuperación tras fallos
requieren diseño y pruebas antes de cualquier integración.

El coordinador utiliza una cola de 64 comandos y descarta líneas de más de 16
bytes. La entrada saturada aplica contrapresión. El reloj se comprueba antes de
consumir cada comando para que una ráfaga continua no impida la revisión periódica.
Las pruebas de gate.rs verifican propiedad única, agrupación de 16 000 avisos y
1 000 carreras entre finalización y aviso. Compilar ese archivo con
`rustc --edition=2021 --test experiments/worker-rust/gate.rs -o gate-tests` y ejecutar
el binario. La prueba Node comprueba también recuperación después de entrada inválida.
Estas pruebas solo validan la coordinación en memoria.

## Resultado del 21 de diciembre de 2026

En Windows, compilación `rustc -O` y cinco procesos independientes. El
tiempo hasta la primera respuesta fue 61,885; 41,389; 45,233; 58,453 y
47,661 ms, con promedio 50,924 ms. A los tres segundos cada proceso
ocupaba 5 775 360 bytes de working set, aproximadamente 5,51 MiB.
Repetir con `dotnet run --file experiments/worker-rust/measure.cs -c Release -- obj/worker-rust.exe`.
La prueba funcional se ejecuta con `node experiments/worker-rust/test.cjs obj/worker-rust.exe`.

El contenedor Worker existente mostró 265,2 MiB en una lectura puntual
de Docker. Es otro sistema operativo y otra carga, por lo que no es una
comparación equivalente. El proceso Rust todavía no escucha PostgreSQL,
no consulta inquilinos y no ejecuta trabajos. El temporizador se modificó
para no reiniciar el plazo con cada aviso y se probó en un ensayo de señales.
Integrarlo hoy sumaría otro proceso sin permitir detener
el Worker, y no demuestra ninguna reducción de RAM. Se descarta la integración
de este prototipo. Falta construir y comparar una implementación funcional
completa para evaluar la sustitución.
