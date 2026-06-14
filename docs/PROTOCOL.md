# LNCP — Local Network Chat Protocol

**Version 1.0 — Protocol Specification**

---

## 1. Overview and Design Goals

LNCP (Local Network Chat Protocol) is a custom application-layer protocol for
one-to-one text chat between two hosts on the same local network (LAN). It is
built directly on top of UDP (for peer discovery) and TCP (for the conversation).

Two roles participate:

| Role          | Responsibility                                                        |
|---------------|-----------------------------------------------------------------------|
| **Initiator** | Starts communication. Broadcasts a discovery request, then listens.   |
| **Recipient** | Listens for discovery requests addressed to its nickname, then connects back and chats. |

### Design goals

1. **Zero pre-configuration.** A peer is found by *nickname* via UDP broadcast —
   no IP addresses or central server needed.
2. **Human-readable wire format.** Like HTTP and SMTP, every message is a UTF-8,
   line-oriented frame (`LNCP/1.0 <VERB>` start line + `Key: Value` headers + body).
   This makes the protocol easy to debug, log, and reason about.
3. **Reliable, ordered delivery for the conversation.** All conversation traffic
   runs over a single TCP connection, so LNCP does not re-implement reliability.
4. **Deterministic, simple state machine.** Communication is *simplex* and
   *stop-and-wait*: a side may only transmit when it is its turn, and every
   message must be answered before the next one is sent.
5. **Bounded waiting.** Each request carries a **deadline**; an Initiator never
   waits indefinitely for a Recipient.

### Design influences

LNCP borrows the **request line + headers + blank line + body** structure from
**HTTP**, the **textual verb/status convention** from **SMTP** (e.g. `ACCEPT`/`REJECT`
resemble SMTP reply codes), and the **explicit session teardown** (`CLS`) from
connection-oriented protocols like **FTP**'s `QUIT`.

---

## 2. Transport and Encoding Rules

| Aspect              | Rule                                                                 |
|---------------------|----------------------------------------------------------------------|
| Discovery transport | UDP broadcast to `255.255.255.255`, destination port **45678**.      |
| Conversation transport | TCP, port chosen by the Initiator and advertised in discovery.    |
| Character encoding  | **UTF-8** for all header text and message bodies.                    |
| Line terminator     | **CRLF** (`\r\n`).                                                    |
| Header section end  | A single blank line (`CRLF CRLF`).                                    |
| Header syntax       | `Name: value` — names are case-insensitive, values are trimmed.      |
| Start line          | `LNCP/1.0 <VERB-or-TYPE>` — identifies protocol, version, and purpose.|
| Body length         | Given explicitly by the `Content-Length` header (in bytes).          |
| Timestamps          | Unix time in **milliseconds** since the epoch (UTC).                  |
| Identifiers         | UUID version 4, formatted as `8-4-4-4-12` hex (`Guid` "D" format).    |

All numeric header values are decimal ASCII. Any datagram or frame that does not
begin with the exact token `LNCP/1.0` is treated as foreign traffic and ignored.

---

## 3. Message Types

LNCP defines **one UDP message** (discovery) and **four TCP message types** (the
four purposes required by the assignment). Every TCP message carries a **type
prefix** in its start line.

| Layer | Type / Verb | Token      | Direction              | Purpose                                  |
|-------|-------------|------------|------------------------|------------------------------------------|
| UDP   | Discovery   | `DISCOVER` | Initiator → broadcast  | Announce a chat request for a nickname.  |
| TCP   | Handshaking | `HSK`      | Recipient → Initiator  | Prove which request this connection answers (carries the UUID). |
| TCP   | Handshaking response | `HSR` | Initiator → Recipient | Accept or reject the handshake.          |
| TCP   | Text        | `TXT`      | Either direction       | A line of chat text.                     |
| TCP   | Close       | `CLS`      | Either direction       | Request / acknowledge connection close.  |

---

## 4. Message Format Definitions

### 4.1 Discovery (UDP) — `DISCOVER`

Sent once as a single broadcast datagram.

```
LNCP/1.0 DISCOVER\r\n
Request-Id: 7d3f8e2a-1c4b-4f6a-9a0e-2b6d5c8f1e90\r\n
Recipient: alice\r\n
Deadline: 1718380800000\r\n
Tcp-Port: 49152\r\n
\r\n
```

| Field        | Header       | Type            | Required | Description                                       |
|--------------|--------------|-----------------|----------|---------------------------------------------------|
| Request UUID | `Request-Id` | UUID            | Yes      | Randomly generated; identifies this request.      |
| Nickname     | `Recipient`  | UTF-8 string    | Yes      | Intended communication partner's nickname.        |
| Deadline     | `Deadline`   | unix-ms (int64) | Yes      | Absolute time after which the request is invalid. |
| TCP port     | `Tcp-Port`   | int (1–65535)   | Yes      | Port on which the Initiator is now listening.     |

The Initiator's IP address is **not** carried in a header — it is taken from the
UDP packet's source address by the Recipient.

### 4.2 Handshaking — `HSK`

First message the Recipient sends on the new TCP connection.

```
LNCP/1.0 HSK\r\n
Seq: 1\r\n
Request-Id: 7d3f8e2a-1c4b-4f6a-9a0e-2b6d5c8f1e90\r\n
Content-Length: 0\r\n
\r\n
```

| Header         | Required | Description                                              |
|----------------|----------|----------------------------------------------------------|
| `Seq`          | Yes      | Sender's monotonic sequence number (starts at 1).        |
| `Request-Id`   | Yes      | The UUID copied from the discovery request being answered.|
| `Content-Length` | Yes    | Always `0` for HSK.                                       |

### 4.3 Handshaking response — `HSR`

The Initiator's verdict on the handshake.

```
LNCP/1.0 HSR\r\n
Seq: 1\r\n
Status: ACCEPT\r\n
Content-Length: 0\r\n
\r\n
```

Rejection example:

```
LNCP/1.0 HSR\r\n
Seq: 1\r\n
Status: REJECT\r\n
Reason: deadline-expired\r\n
Content-Length: 0\r\n
\r\n
```

| Header   | Required        | Description                                                |
|----------|-----------------|------------------------------------------------------------|
| `Seq`    | Yes             | Sequence number.                                           |
| `Status` | Yes             | `ACCEPT` or `REJECT`.                                       |
| `Reason` | On REJECT (opt) | Machine-friendly reason token (see §7).                    |

### 4.4 Text — `TXT`

A line of chat. The body is the message text.

```
LNCP/1.0 TXT\r\n
Seq: 2\r\n
Content-Length: 13\r\n
\r\n
Hello, Alice!
```

| Header           | Required | Description                                   |
|------------------|----------|-----------------------------------------------|
| `Seq`            | Yes      | Sequence number.                              |
| `Content-Length` | Yes      | Number of UTF-8 body bytes that follow.       |
| *(body)*         | —        | The chat text (not newline-terminated).       |

### 4.5 Close — `CLS`

Requests teardown of the conversation. The peer answers with its own `CLS`,
then both sides close the TCP socket.

```
LNCP/1.0 CLS\r\n
Seq: 5\r\n
Reason: user requested close\r\n
Content-Length: 0\r\n
\r\n
```

| Header   | Required | Description                               |
|----------|----------|-------------------------------------------|
| `Seq`    | Yes      | Sequence number.                          |
| `Reason` | Optional | Human-readable close reason.              |

---

## 5. Communication Workflow

```
   INITIATOR                                            RECIPIENT
   =========                                            =========
       |                                                    |
       |  (1) start TCP listener on port P                  |  (listening on UDP 45678)
       |                                                    |
       |  (2) UDP broadcast DISCOVER                        |
       |      {Recipient=bob, Deadline, Tcp-Port=P, UUID}   |
       | -------------------------------------------------> |
       |                                                    |  nickname == "bob"?  deadline ok?
       |                                                    |  user accepts?
       |                                                    |
       |  (3) TCP connect to Initiator-IP:P                 |
       | <================================================  |
       |                                                    |
       |             HSK { Request-Id = UUID }              |
       | <------------------------------------------------  |
       |                                                    |
       |   verify: UUID known?  deadline not passed?        |
       |                                                    |
       |             HSR { Status = ACCEPT }                |
       | ------------------------------------------------>  |
       |                                                    |
       | ===================  CHAT  ====================    |
       |             TXT "hi initiator"                     |   (Recipient speaks first)
       | <------------------------------------------------  |
       |             TXT "hi bob"                           |
       | ------------------------------------------------>  |
       |                       ...                          |
       |             CLS (either side)                      |
       | <----------------------------------------------->  |
       |             CLS (acknowledgement)                  |
       |                                                    |
       |   both close the TCP connection                    |
       v                                                    v
```

**Turn-taking rule.** After the handshake, exactly one side "holds the turn".
The holder sends one `TXT` (or a `CLS`) and then yields the turn to the peer.
Because the Initiator sends the last handshake message (`HSR ACCEPT`), the
**Recipient holds the first turn** of the chat.

---

## 6. State Transitions

### 6.1 Initiator state machine

```
 [IDLE]
    | start listener, send DISCOVER
    v
 [WAIT_CONNECT] --- deadline expires ---> [CLOSED]
    | TCP connection accepted
    v
 [WAIT_HSK] --- not HSK / bad frame ---> send HSR REJECT --> [CLOSED]
    | HSK received
    v
 [VERIFY]
    |  UUID mismatch  -> HSR REJECT(unknown-request) -> [CLOSED]
    |  past deadline  -> HSR REJECT(deadline-expired) -> [CLOSED]
    |  valid          -> HSR ACCEPT
    v
 [CHAT_RECV]  <-->  [CHAT_SEND]      (alternating turns)
    |  receive CLS  -> send CLS      -> [CLOSED]
    |  send CLS     -> receive CLS   -> [CLOSED]
    v
 [CLOSED]
```

### 6.2 Recipient state machine

```
 [LISTEN_UDP]
    | DISCOVER for my nickname, not expired, user accepts
    v
 [CONNECTING] --- TCP connect fails ---> [LISTEN_UDP]
    | connected
    v
 [SEND_HSK] -> send HSK(UUID)
    v
 [WAIT_HSR]
    |  REJECT / no response -> [LISTEN_UDP]
    |  ACCEPT
    v
 [CHAT_SEND]  <-->  [CHAT_RECV]      (alternating turns)
    |  send/receive CLS -> [LISTEN_UDP]
    v
 [LISTEN_UDP]   (ready for the next request)
```

---

## 7. Error Handling

| Condition                                   | Detected by | Action                                                        |
|---------------------------------------------|-------------|---------------------------------------------------------------|
| Datagram not starting with `LNCP/1.0`       | Recipient   | Ignore silently (foreign traffic).                            |
| Malformed / incomplete discovery datagram   | Recipient   | Ignore silently.                                              |
| `Recipient` nickname does not match         | Recipient   | Ignore (not addressed to me).                                 |
| Deadline already passed when datagram seen   | Recipient   | Do not connect; keep listening.                               |
| User declines the request                   | Recipient   | Do not connect; keep listening.                               |
| TCP connect to Initiator fails              | Recipient   | Report error; keep listening.                                 |
| First TCP message is not `HSK`              | Initiator   | Send `HSR REJECT(expected-handshake)`, close.                 |
| Handshake `Request-Id` is unknown           | Initiator   | Send `HSR REJECT(unknown-request)`, close.                    |
| Deadline passed before handshake arrives    | Initiator   | Send `HSR REJECT(deadline-expired)`, close.                   |
| No Recipient connects before deadline       | Initiator   | Stop listening, exit.                                         |
| `HSR` is `REJECT` or absent                  | Recipient   | Report reason, abort, keep listening.                         |
| Invalid frame (bad start line, bad length)  | Either      | Raise protocol error, close the connection.                  |
| `Content-Length` exceeds 64 KiB             | Either      | Reject frame as malformed, close.                            |
| Peer closes socket mid-message              | Either      | Treat as abnormal disconnect, end the session.               |
| Unexpected message type during chat         | Either      | Log and ignore (does not consume the turn).                  |

**Defined `Reason` tokens:** `unknown-request`, `deadline-expired`,
`expected-handshake`. Bodies of `CLS` reasons are free text.

---

## 8. Assumptions and Limitations

1. **Single LAN / broadcast domain.** Discovery relies on UDP broadcast, which
   does not cross routers. Both peers must share the same subnet.
2. **Nicknames are not authenticated.** Any host may claim any nickname; LNCP
   provides no identity verification or encryption. It is intended for trusted
   local networks and educational use.
3. **One conversation at a time.** An Initiator serves a single Recipient per
   run; a Recipient handles one conversation at a time before resuming listening.
4. **Stop-and-wait, half-duplex chat.** A side cannot send two messages in a row;
   it must receive a reply first. This keeps the state machine simple but means
   the protocol is not suited to high-throughput or full-duplex messaging.
5. **No message persistence or delivery receipts** beyond the implicit ordering
   guaranteed by TCP and the turn-taking rule.
6. **Fixed discovery port (45678).** Both sides must agree on it; it is a
   protocol constant in this version.
7. **Clock-based deadline.** The deadline is an absolute timestamp; peers are
   assumed to have roughly synchronized clocks (true within a LAN in practice).

---

## 9. Glossary

| Term        | Meaning                                                              |
|-------------|---------------------------------------------------------------------|
| Initiator   | The peer that starts the conversation by broadcasting discovery.    |
| Recipient   | The peer that answers a discovery request for its nickname.         |
| Handshake   | The `HSK` / `HSR` exchange that validates a connection.             |
| Turn        | The right to transmit one message; alternates after each `TXT`.     |
| Deadline    | Absolute time after which a discovery request is no longer valid.   |
| Frame       | One complete on-the-wire message (start line + headers + body).     |
