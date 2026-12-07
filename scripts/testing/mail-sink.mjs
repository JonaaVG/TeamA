import { randomUUID } from 'node:crypto'
import { mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs'
import { createServer } from 'node:net'
import { join, resolve } from 'node:path'
import { createSecureContext, TLSSocket } from 'node:tls'

const [portArgument, directory] = process.argv.slice(2)
const port = Number(portArgument)
if (!/^\d+$/.test(portArgument ?? '') || port > 65535 || !directory) {
  throw new Error('Usage: node mail-sink.mjs <port> <mail-directory>')
}

const {
  LOCAL_TEST_SMTP_CERT: certPath,
  LOCAL_TEST_SMTP_KEY: keyPath,
  LOCAL_TEST_SMTP_USERNAME: username,
  LOCAL_TEST_SMTP_PASSWORD: password,
} = process.env
if (!certPath || !keyPath || !username || !password) {
  throw new Error('The local SMTP certificate, key, username and password are required.')
}

const secureContext = createSecureContext({
  cert: readFileSync(certPath),
  key: readFileSync(keyPath),
  minVersion: 'TLSv1.2',
})
const mailDirectory = resolve(directory)
mkdirSync(mailDirectory, { recursive: true })

const maxMessageBytes = 1_000_000
const maxCommandBytes = 4096
const crlf = Buffer.from('\r\n')

function captureMessage(lines, bytes) {
  const timestamp = new Date().toISOString().replace(/\D/g, '')
  const destination = join(mailDirectory, timestamp + '-' + randomUUID() + '.eml')
  const temporary = destination + '.tmp'
  try {
    writeFileSync(temporary, Buffer.concat(lines, bytes), { flag: 'wx', mode: 0o600 })
    renameSync(temporary, destination)
  } catch (error) {
    rmSync(temporary, { force: true })
    throw error
  }
}

function handleSession(socket) {
  let connection = socket
  let encrypted = false
  let authenticated = false
  let awaitingPlainCredentials = false
  let senderAccepted = false
  let recipientAccepted = false
  let pending = Buffer.alloc(0)
  let message = null
  let messageBytes = 0

  const reply = (line) => connection.write(line + '\r\n')

  function resetEnvelope() {
    senderAccepted = false
    recipientAccepted = false
    message = null
    messageBytes = 0
  }

  function authenticate(encoded) {
    awaitingPlainCredentials = false
    const fields = Buffer.from(encoded, 'base64').toString('utf8').split('\0')
    authenticated = fields.length === 3 && fields[1] === username && fields[2] === password
    reply(authenticated ? '235 Authentication accepted' : '535 Authentication rejected')
  }

  function finishMessage() {
    try {
      captureMessage(message, messageBytes)
      reply('250 Stored locally')
    } catch (error) {
      console.error('Local SMTP capture failed (' + (error.code ?? 'unknown') + ').')
      reply('451 Local capture failed')
    }
    resetEnvelope()
  }

  function startTls() {
    socket.removeListener('data', read)
    pending = Buffer.alloc(0)
    socket.write('220 Ready to start TLS\r\n', () => {
      connection = new TLSSocket(socket, { isServer: true, secureContext })
      encrypted = true
      resetEnvelope()
      connection.setTimeout(30000, () => connection.destroy())
      connection.on('error', () => connection.destroy())
      connection.on('data', read)
    })
  }

  function read(chunk) {
    pending = Buffer.concat([pending, chunk])
    while (true) {
      const newline = pending.indexOf(0x0a)
      const limit = message === null ? maxCommandBytes : maxMessageBytes - messageBytes + 3
      if ((newline === -1 ? pending.length : newline) > limit) {
        connection.end('552 SMTP line or message too large\r\n')
        return
      }
      if (newline === -1) return
      const end = pending[newline - 1] === 0x0d ? newline - 1 : newline
      const line = pending.subarray(0, end)
      pending = pending.subarray(newline + 1)

      if (message !== null) {
        if (line.length === 1 && line[0] === 0x2e) {
          finishMessage()
        } else {
          const content = line[0] === 0x2e && line[1] === 0x2e ? line.subarray(1) : line
          messageBytes += content.length + crlf.length
          if (messageBytes > maxMessageBytes) {
            connection.end('552 SMTP message too large\r\n')
            return
          }
          message.push(content, crlf)
        }
        continue
      }

      const text = line.toString('utf8')
      if (awaitingPlainCredentials) {
        authenticate(text)
        continue
      }

      const [verb, argument, credentials] = text.trimEnd().split(/ +/, 3)
      switch (verb.toUpperCase()) {
        case 'EHLO':
        case 'HELO':
          resetEnvelope()
          reply('250-localhost\r\n' + (encrypted ? '250 AUTH PLAIN' : '250 STARTTLS'))
          break
        case 'STARTTLS':
          if (encrypted) {
            reply('503 TLS is already active')
            break
          }
          startTls()
          return
        case 'AUTH':
          if (!encrypted) {
            reply('538 Encryption required for authentication')
          } else if (argument?.toUpperCase() !== 'PLAIN') {
            reply('504 Unsupported authentication mechanism')
          } else if (credentials === undefined) {
            awaitingPlainCredentials = true
            reply('334 ')
          } else {
            authenticate(credentials)
          }
          break
        case 'MAIL':
          resetEnvelope()
          senderAccepted = authenticated
          reply(senderAccepted ? '250 OK' : '530 Authentication required')
          break
        case 'RCPT':
          recipientAccepted = senderAccepted
          reply(recipientAccepted ? '250 OK' : '503 MAIL required before RCPT')
          break
        case 'DATA':
          if (recipientAccepted) {
            message = []
            reply('354 End with <CRLF>.<CRLF>')
          } else {
            reply('503 RCPT required before DATA')
          }
          break
        case 'RSET':
          resetEnvelope()
          reply('250 OK')
          break
        case 'NOOP':
          reply('250 OK')
          break
        case 'QUIT':
          connection.end('221 Bye\r\n')
          return
        default:
          reply('500 Unsupported command')
      }
    }
  }

  socket.setTimeout(30000, () => socket.destroy())
  socket.on('error', () => socket.destroy())
  socket.on('data', read)
  reply('220 localhost Ready')
}

const server = createServer(handleSession)
server.listen(port, '127.0.0.1', () => console.log('SMTP_READY=' + server.address().port))
