#!/usr/bin/env bash
set -euo pipefail
export MSYS_NO_PATHCONV=1

cd "$1"
molde() { dotnet run --project tools/Molde -- "$@"; }

molde feature Customers --con-dueño
molde feature Orders
molde comando RegisterCustomer --feature Customers --alta
molde query GetCustomer --feature Customers --por-id
molde comando ArchiveCustomer --feature Customers --por-id
molde comando UpdateCustomer --feature Customers --edicion
molde query GetCustomerStatus --feature Customers
molde query ListRecentCustomers --feature Customers --listado --ruta /recent
molde comando PlaceOrder --feature Orders
molde evento CustomerRegistered --feature Customers
molde contract CustomerRegistered --feature Customers --para Orders
molde consumidor ApplyPaymentReceived --feature Orders --de Payments --evento PaymentReceived

git add -A
GIT_AUTHOR_NAME=fst GIT_AUTHOR_EMAIL=fst@example.invalid GIT_COMMITTER_NAME=fst GIT_COMMITTER_EMAIL=fst@example.invalid \
  git commit -q -m "Dos features que se hablan por contract y una pieza de cada tipo, generadas con tools/Molde"
