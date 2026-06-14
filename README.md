# LNCP — Local Network Chat

A custom application-layer chat protocol for a local network, implemented in
.NET. An **Initiator** discovers a **Recipient** by nickname over a UDP
broadcast, the Recipient connects back over TCP, the two perform a handshake,
and then exchange text messages in a simple stop-and-wait fashion.

The full protocol specification is in **[`docs/PROTOCOL.md`](docs/PROTOCOL.md)**.

## Project layout

```
LNCP.sln
src/
  Lncp.Protocol/    shared library: message types, wire format, framing
  Lncp.Initiator/   console app — starts communication (UDP broadcast + TCP listen)
  Lncp.Recipient/   console app — answers a discovery request and connects back
docs/
  PROTOCOL.md       the protocol specification document
```

## Build

```bash
dotnet build
```

## Run

Open **two terminals** on the same machine (or two machines on the same LAN).

**Terminal 1 — Recipient** (nickname `alice`, auto-accept incoming requests):

```bash
dotnet run --project src/Lncp.Recipient -- alice --auto
```

**Terminal 2 — Initiator** (look for `alice`, wait up to 30 seconds):

```bash
dotnet run --project src/Lncp.Initiator -- alice 30
```

The Initiator broadcasts, Alice connects back and the handshake completes.
Alice speaks first (she holds the first turn); then the two alternate. Type
`/quit` on either side to close the conversation gracefully.

### Command-line arguments

**Initiator:** `<recipient-nickname> [deadlineSeconds] [tcpPort]`
- `recipient-nickname` — who to look for (required)
- `deadlineSeconds` — how long to wait for a connection (default `30`)
- `tcpPort` — port to listen on (default `0` = OS-assigned)

**Recipient:** `<my-nickname> [--auto]`
- `my-nickname` — nickname this peer answers to (required)
- `--auto` — accept matching requests without prompting

## Trying the error cases

- **Wrong nickname:** run the Recipient as `bob` but the Initiator looking for
  `alice` → the Recipient ignores the broadcast and the Initiator times out at
  its deadline.
- **Deadline expiry:** start the Initiator with a short deadline (e.g. `2`
  seconds) and don't run a Recipient → the Initiator reports the expiry and exits.
- **Decline:** run the Recipient without `--auto` and answer `n` at the prompt.
