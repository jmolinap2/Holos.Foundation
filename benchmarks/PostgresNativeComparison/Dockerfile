FROM rust:1.94-slim AS rust
FROM mcr.microsoft.com/dotnet/sdk:11.0
COPY --from=rust /usr/local/rustup /usr/local/rustup
COPY --from=rust /usr/local/cargo/bin/rustup /usr/local/bin/rustc
ENV RUSTUP_HOME=/usr/local/rustup
RUN apt-get update && apt-get install -y --no-install-recommends g++ libpq-dev && rm -rf /var/lib/apt/lists/*
