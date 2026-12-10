FROM postgres:17-alpine
COPY --chmod=0644 01-schema.sql 02-demo.sql /docker-entrypoint-initdb.d/
