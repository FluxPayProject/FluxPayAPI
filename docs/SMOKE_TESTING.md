# Smoke testing

This happy path verifies sign-in, card attachment, deposits, contacts, transfers and transaction history through the web application.

## Local environment

From the repository root, with Docker running and the local Entra ID registration configured, provide `ENTRA_ID_AUTH_SECRET` in the shell environment and run:

```sh
docker compose up --build --detach --wait
```

Open <http://localhost:7000/app/transactions>. Configure the local callback and HTTPS endpoint if required by the Entra ID registration. See the [Entra ID setup](entra-id/README.md) for the authentication prerequisites. Sign in with a dedicated test account that has the User role and is active.

New ordinary users receive a starting wallet balance of €100 in local Development, Docker and AKS dev. The Consumer setting `NewUserSeedBalance` controls this amount and defaults to zero. It applies only when the account and wallet are initially created. Existing users retain their current balances on subsequent sign-ins.

The Consumer service automatically creates demo users, wallets and transaction history on an empty database when `ShouldCreateSeeds` is enabled (the Docker configuration enables it). The seeded active recipient is available for transfers and contact search:

| Field | Value |
| --- | --- |
| Email | `alice@gmail.com` |
| User ID | `d279dc2e-e4c0-4728-a8ea-bc4d3f84e1ab` |
| Initial wallet balance | €1000 |

Use a separate local database with no existing users if the seed data is absent. The seed initializer skips databases that already contain users. Demo recipients are application records, while sign-in uses a configured Entra ID test account.

## Test card

Use the following synthetic card data in the local application.

| Field | Value |
| --- | --- |
| Cardholder name | `Smoke Test` |
| Card number | `4111 1111 1111 1111` |
| Expiry date | `12/99` |
| Security code | `123` |

The card form accepts 16 digits and inserts spaces automatically. Visa numbers start with `4`. Mastercard numbers start with `51`–`55` or `2221`–`2720`. Enter an unexpired month and year and a three-digit security code. The sample `1234 1234 1234 1234` has an unsupported network prefix.

## Happy path

Record the signed-in account's initial wallet balance as B. Wait for each asynchronous operation to complete before proceeding.

| Step | Action | Expected result |
| --- | --- | --- |
| 1 | Sign in and open Transactions. | The wallet balance and transaction history load. A new test account has a balance of €100. |
| 2 | Open Cards, enter the test card details and click Add card. | The form detects Visa and the new card appears in the wallet. |
| 3 | Open Deposit, select the card ending in 1111, enter 100 EUR and click Add funds. | The deposit completes. Transactions shows the deposit and a wallet balance of B + €100. |
| 4 | Open Contacts, search for `alice@gmail.com` and click Add contact. | Alice appears in the saved contacts. |
| 5 | Open Transactions, select Alice as recipient, enter 25 EUR and click Send money. | The transfer completes, appears in history and the wallet balance is B + €75. |
| 6 | Reload the page and revisit Cards, Contacts and Transactions. | The card, contact, both transactions and updated balance persist. |
| 7 | Remove the test card and the saved contact, then log out. | The card and contact disappear and the sign-in screen is shown. |

On subsequent runs, record the new starting balance. If the test card or contact already exists, remove it before repeating the corresponding add operation. Prior transactions remain in the history.
