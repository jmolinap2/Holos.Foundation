# Holos.Worker

BatchCounter.Count agrupa una lista con selectores puros, filtra por frecuencia mínima y ordena los resultados por frecuencia descendente y primera aparición. El parámetro de salida indica si el cálculo usó C++. Se valida la igualdad de claves en .NET. Una colisión activa el recuento administrado.

El paquete incluye el binario Linux x64 para lotes de 128 a 65 536 filas. Otras plataformas, tamaños y sistemas sin la biblioteca compatible usan LINQ. El búfer temporal se reutiliza y solo contiene enteros. La reducción de asignaciones del recuento no equivale a una reducción de RAM del servicio completo.

Desde la raíz de Foundation en Linux x64 se puede reproducir la verificación con una caché de NuGet limpia.

```sh
mkdir -p src/Holos.Worker/obj/native
g++ -std=c++17 -O3 -Wall -Wextra -Werror -fPIC -shared -fno-exceptions -fno-rtti src/Holos.Worker/Native/count_groups.cpp -o src/Holos.Worker/obj/native/libholos_worker.so
dotnet pack src/Holos.Worker -c Release -o nupkg
dotnet restore benchmarks/WorkerCounts --source ./nupkg
dotnet run --project benchmarks/WorkerCounts --no-restore -c Release -- --native
```

La etiqueta worker-v0.1.0 publica únicamente este paquete. Los módulos de negocio permanecen en el consumidor.
