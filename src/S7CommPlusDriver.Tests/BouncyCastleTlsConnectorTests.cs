using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;
using Org.BouncyCastle.X509;
using S7CommPlusDriver.Tls;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using static S7CommPlusDriver.Tests.PlaintextCreateObjectResponseTests;
using System.Threading;
using Xunit;
using TlsCertificate = Org.BouncyCastle.Tls.Certificate;
using TlsProtocolVersion = Org.BouncyCastle.Tls.ProtocolVersion;

namespace S7CommPlusDriver.Tests
{
    public sealed class BouncyCastleTlsConnectorTests
    {
        private const string OmsExporterLabel = "EXPERIMENTAL_OMS";
        private const int OmsExporterSecretLength = 32;

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void OmsExporterSecretAndApplicationDataWorkWithOwnedAndBorrowedCallbacks(bool borrowed, bool pinned)
        {
            var serverInput = new BlockingInputStream();
            BouncyCastleTlsConnector? connector = null;
            var serverOutput = new CallbackOutputStream(
                (data, offset, count) => connector!.ReadCompleted(Copy(data, offset, count), count));
            var callback = new LoopbackConnectorCallback(serverInput);
            using var plaintextReady = new ManualResetEventSlim();
            byte[]? plaintext = null;
            var marker = System.Text.Encoding.UTF8.GetBytes("TLS application data");
            callback.DataAvailable = () =>
            {
                var buffer = new byte[4096];
                var count = connector!.Receive(ref buffer, buffer.Length);
                plaintext = Copy(buffer, 0, count);
                plaintextReady.Set();
            };
            IS7TlsConnectorCallback sink = borrowed ? new BorrowedLoopbackCallback(callback, (data, count) =>
            {
                plaintext = Copy(data, 0, count);
                plaintextReady.Set();
            }) : callback;
            var server = new ExporterTlsServer();
            using var sha = System.Security.Cryptography.SHA256.Create();
            var options = new S7CommPlusClientOptions { SecurityMode = S7CommPlusSecurityMode.Tls };
            if (pinned)
            {
                var pin = sha.ComputeHash(server.Leaf);
                options.ServerCertificateSha256Pin = pin;
                pin[0] ^= 1;
                options.ServerCertificateSha256Pin![1] ^= 1;
                options.ServerCertificateValidator = der => System.Linq.Enumerable.SequenceEqual(der, server.Leaf);
            }
            connector = new BouncyCastleTlsConnector(sink, options);
            Exception? serverException = null;

            var serverThread = new Thread(() =>
            {
                try
                {
                    var protocol = new TlsServerProtocol(serverInput, serverOutput);
                    protocol.Accept(server);
                    protocol.Stream.Write(marker, 0, marker.Length);
                    protocol.Stream.Flush();
                }
                catch (Exception ex)
                {
                    serverException = ex;
                }
            })
            {
                IsBackground = true,
                Name = "S7CommPlus test TLS server"
            };

            try
            {
                serverThread.Start();
                connector.StartHandshake();

                Assert.True(serverThread.Join(TimeSpan.FromSeconds(10)), "TLS server handshake did not complete.");
                Assert.Null(serverException);
                Assert.True(plaintextReady.Wait(TimeSpan.FromSeconds(10)), "TLS application data was not delivered.");
                Assert.Equal(marker, plaintext);
                Assert.Equal(server.Leaf, options.ObservedServerCertificate);

                var firstExport = connector.GetOmsExporterSecret();
                var secondExport = connector.GetOmsExporterSecret();

                Assert.Equal(OmsExporterSecretLength, firstExport.Length);
                Assert.Equal(server.OmsExporterSecret, firstExport);
                Assert.Equal(firstExport, secondExport);
                Assert.NotSame(firstExport, secondExport);
            }
            finally
            {
                connector.Dispose();
                serverInput.Complete();
            }
        }

        private sealed class TestCertificate : TlsServerCertificate
        {
            public TlsCertificate? Chain { get; set; }
            public TlsCertificate Certificate => Chain ?? throw new IOException("unavailable");
            public CertificateStatus CertificateStatus => null!;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RequiredChecksRejectMissingCallbackAndUnreadableLeaf(bool pin)
        {
            var options = new S7CommPlusClientOptions { SecurityMode = S7CommPlusSecurityMode.Tls };
            if (pin)
                options.ServerCertificateSha256Pin = new byte[32];
            else
                options.ServerCertificateValidator = _ => true;

            var skipped = new BouncyCastleTlsConnector.ServerAuthentication(options);
            var missing = Assert.Throws<TlsFatalAlert>(skipped.EnsureChecked);
            Assert.True(skipped.IsRejection(missing));

            var unreadable = new BouncyCastleTlsConnector.ServerAuthentication(options);
            var failure = Assert.Throws<TlsFatalAlert>(() => unreadable.NotifyServerCertificate(new TestCertificate()));
            Assert.True(unreadable.IsRejection(failure));
            Assert.Null(options.ObservedServerCertificate);
        }

        [Fact]
        public void OnlyLocalDecryptErrorsAfterSuccessfulChecksAreReclassified()
        {
            var auth = new BouncyCastleTlsConnector.ServerAuthentication(new S7CommPlusClientOptions
            {
                SecurityMode = S7CommPlusSecurityMode.Tls,
                ServerCertificateValidator = _ => true
            });
            var local = new TlsFatalAlert(AlertDescription.decrypt_error);
            Assert.False(auth.IsRejection(local));
            var server = new ExporterTlsServer();
            var leaf = new BcTlsCrypto(new SecureRandom()).CreateCertificate(server.Leaf);
            auth.NotifyServerCertificate(new TestCertificate
            {
                Chain = new TlsCertificate(TlsUtilities.EmptyBytes, new[] { new CertificateEntry(leaf, null) })
            });
            auth.EnsureChecked();
            Assert.True(auth.IsRejection(local));
            Assert.False(auth.IsRejection(new TlsFatalAlertReceived(AlertDescription.decrypt_error)));
            Assert.False(auth.IsRejection(new TlsFatalAlert(AlertDescription.decode_error)));
            Assert.False(auth.IsRejection(new EndOfStreamException()));
        }

        [Fact]
        public void ObservationAloneDoesNotRequireACertificateOrReclassifyTlsFailures()
        {
            var options = new S7CommPlusClientOptions();
            var auth = new BouncyCastleTlsConnector.ServerAuthentication(options);
            auth.EnsureChecked();
            auth.NotifyServerCertificate(new TestCertificate());
            auth.EnsureChecked();
            Assert.Null(options.ObservedServerCertificate);
            Assert.False(auth.IsRejection(new TlsFatalAlert(AlertDescription.decrypt_error)));
        }

        [Theory]
        [InlineData("wrong pin")]
        [InlineData("last byte")]
        [InlineData("issuer pin")]
        [InlineData("wrong signing key")]
        [InlineData("validator veto")]
        [InlineData("validator throws")]
        public async Task CertificateRejectionStopsBeforeSessionSetup(string reason)
        {
            var server = new ExporterTlsServer(reason == "issuer pin", reason == "wrong signing key");
            using var sha = System.Security.Cryptography.SHA256.Create();
            var pin = sha.ComputeHash(server.Issuer ?? server.Leaf);
            if (reason == "last byte")
                pin[31] ^= 1;
            bool pinMismatch = reason is "wrong pin" or "last byte" or "issuer pin";
            if (reason == "wrong pin")
                pin[0] ^= 1;

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                bool called = false;
                await using var client = new S7CommPlusClient(new S7CommPlusClientOptions
                {
                    Address = "127.0.0.1",
                    Port = ((IPEndPoint)listener.LocalEndpoint).Port,
                    SecurityMode = S7CommPlusSecurityMode.Tls,
                    AutoReconnect = true,
                    ServerCertificateSha256Pin = reason == "validator throws" ? null : pin,
                    ServerCertificateValidator = der =>
                    {
                        called = true;
                        der[0] ^= 1;
                        if (reason == "validator throws")
                            throw new InvalidOperationException("private callback details");
                        return reason != "validator veto";
                    }
                });

                var peer = Task.Run(() =>
                {
                    using var stream = AcceptCotpConnection(listener);
                    var probe = ReadTpkt(stream);
                    Assert.Equal(Functioncode.InitSsl, (probe[14] << 8) | probe[15]);
                    SendResponse(stream, probe, new byte[] { 1, 0x32, 0, 0, 5, 0xb3, 0, 0, 0, 0, 0x34, 0 });

                    var protocol = new TlsServerProtocol();
                    protocol.Accept(server);
                    var alert = Assert.Throws<TlsFatalAlertReceived>(() =>
                    {
                        while (!protocol.IsConnected)
                        {
                            var packet = ReadTpkt(stream);
                            protocol.OfferInput(packet, 7, packet.Length - 7);
                            while (protocol.GetAvailableOutputBytes() > 0)
                            {
                                int size = Math.Min(900, protocol.GetAvailableOutputBytes());
                                var output = new byte[size + 7];
                                new byte[] { 3, 0, (byte)(output.Length >> 8), (byte)output.Length, 2, 0xf0, 0x80 }.CopyTo(output, 0);
                                protocol.ReadOutput(output, 7, size);
                                stream.Write(output, 0, output.Length);
                            }
                        }
                    });
                    Assert.Equal(reason == "wrong signing key" ? AlertDescription.decrypt_error : AlertDescription.bad_certificate,
                        alert.AlertDescription);
                    Assert.False(protocol.IsConnected);
                });

                var error = await Assert.ThrowsAsync<S7CommPlusConnectionException>(() => client.ConnectAsync());
                await peer;
                Assert.Equal(S7Consts.errTlsServerCertificateRejected, error.ErrorCode);
                Assert.False(error.IsTransient);
                Assert.Equal(S7CommPlusConnectionState.Faulted, client.State);
                Assert.DoesNotContain("private callback details", error.Message);
                Assert.Equal(!pinMismatch, called);
                Assert.False(listener.Pending());
                Assert.Equal(server.Leaf, client.ServerCertificate);
                client.ServerCertificate![0] ^= 1;
                Assert.Equal(server.Leaf, client.ServerCertificate);
            }
            finally
            {
                listener.Stop();
            }
        }

        private static byte[] Copy(byte[] data, int offset, int count)
        {
            var copy = new byte[count];
            Buffer.BlockCopy(data, offset, copy, 0, count);
            return copy;
        }

        private sealed class ExporterTlsServer : DefaultTlsServer
        {
            private readonly AsymmetricKeyParameter _privateKey;
            private readonly byte[] _certificate;
            public byte[] Leaf => (byte[])_certificate.Clone();

            public byte[]? Issuer { get; }

            public ExporterTlsServer(bool includeIssuer = false, bool wrongSigningKey = false)
                : base(new BcTlsCrypto(new SecureRandom()))
            {
                var keyPairGenerator = new RsaKeyPairGenerator();
                keyPairGenerator.Init(new KeyGenerationParameters(Crypto.SecureRandom, 2048));
                var keyPair = keyPairGenerator.GenerateKeyPair();

                _privateKey = wrongSigningKey ? keyPairGenerator.GenerateKeyPair().Private : keyPair.Private;
                var issuer = includeIssuer ? keyPairGenerator.GenerateKeyPair() : null;
                if (issuer != null)
                    Issuer = CreateCertificate(issuer);
                _certificate = CreateCertificate(keyPair, issuer);
            }

            public byte[] OmsExporterSecret { get; private set; } = Array.Empty<byte>();

            public override int[] GetCipherSuites()
            {
                return new[]
                {
                    CipherSuite.TLS_AES_256_GCM_SHA384,
                    CipherSuite.TLS_AES_128_GCM_SHA256
                };
            }

            public override TlsCredentials GetCredentials()
            {
                var tlsCertificate = m_context.Crypto.CreateCertificate(_certificate);
                var leaf = new CertificateEntry(tlsCertificate, null);
                var entries = Issuer == null
                    ? new[] { leaf }
                    : new[] { leaf, new CertificateEntry(m_context.Crypto.CreateCertificate(Issuer), null) };
                var certificate = new TlsCertificate(TlsUtilities.EmptyBytes, entries);
                var signatureAlgorithm = TlsUtilities.ChooseSignatureAndHashAlgorithm(
                    m_context,
                    m_context.SecurityParameters.ClientSigAlgs,
                    SignatureAlgorithm.rsa);

                return new BcDefaultTlsCredentialedSigner(
                    new TlsCryptoParameters(m_context),
                    (BcTlsCrypto)m_context.Crypto,
                    _privateKey,
                    certificate,
                    signatureAlgorithm);
            }

            public override void NotifyHandshakeComplete()
            {
                base.NotifyHandshakeComplete();
                OmsExporterSecret = m_context.ExportKeyingMaterial(
                    OmsExporterLabel,
                    null,
                    OmsExporterSecretLength);
            }

            protected override TlsProtocolVersion[] GetSupportedVersions()
            {
                return TlsProtocolVersion.TLSv13.Only();
            }

            private static byte[] CreateCertificate(AsymmetricCipherKeyPair keyPair, AsymmetricCipherKeyPair? issuer = null)
            {
                var certificateGenerator = new X509V3CertificateGenerator();
                var name = new X509Name("CN=S7CommPlusDriver Test");
                certificateGenerator.SetSerialNumber(BigInteger.One);
                certificateGenerator.SetIssuerDN(name);
                certificateGenerator.SetSubjectDN(issuer == null ? name : new X509Name("CN=PLC Leaf"));
                certificateGenerator.SetNotBefore(DateTime.UtcNow.AddMinutes(-1));
                certificateGenerator.SetNotAfter(DateTime.UtcNow.AddMinutes(5));
                certificateGenerator.SetPublicKey(keyPair.Public);

                return certificateGenerator
                    .Generate(new Asn1SignatureFactory("SHA256WITHRSA", (issuer ?? keyPair).Private))
                    .GetEncoded();
            }
        }

        private sealed class LoopbackConnectorCallback : IS7TlsConnectorCallback
        {
            private readonly BlockingInputStream _serverInput;
            internal Action? DataAvailable;

            public LoopbackConnectorCallback(BlockingInputStream serverInput)
            {
                _serverInput = serverInput;
            }

            public void WriteData(byte[] data, int dataLength)
            {
                _serverInput.Add(data, dataLength);
            }

            public void OnDataAvailable()
            {
                DataAvailable?.Invoke();
            }

            public void OnSslError(int sslError, string sslState)
            {
            }
        }

        private sealed class BorrowedLoopbackCallback : IS7TlsConnectorCallback, IS7TlsPlaintextCallback, IS7TlsRecordCallback
        {
            private readonly LoopbackConnectorCallback _owned;
            private readonly Action<byte[], int> _receive;
            internal BorrowedLoopbackCallback(LoopbackConnectorCallback owned, Action<byte[], int> receive)
            {
                _owned = owned; _receive = receive;
            }
            public void WriteData(byte[] data, int dataLength) => _owned.WriteData(data, dataLength);
            public void WriteEncryptedData(byte[] data, int offset, int count) => _owned.WriteData(Copy(data, offset, count), count);
            public void OnPlaintextData(byte[] data, int dataLength) => _receive(data, dataLength);
            public void OnDataAvailable() => throw new InvalidOperationException("Borrowed TLS delivery must not queue an owned payload.");
            public void OnSslError(int sslError, string sslState) => _owned.OnSslError(sslError, sslState);
        }

        private sealed class BlockingInputStream : Stream
        {
            private readonly BlockingCollection<byte[]> _incoming = new BlockingCollection<byte[]>();
            private byte[] _current = Array.Empty<byte>();
            private int _offset;

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public void Add(byte[] data, int count)
            {
                _incoming.Add(Copy(data, 0, count));
            }

            public void Complete()
            {
                _incoming.CompleteAdding();
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                while (_current == null || _offset >= _current.Length)
                {
                    try
                    {
                        _current = _incoming.Take();
                        _offset = 0;
                    }
                    catch (InvalidOperationException)
                    {
                        return 0;
                    }
                }

                var bytesToCopy = Math.Min(count, _current.Length - _offset);
                Buffer.BlockCopy(_current, _offset, buffer, offset, bytesToCopy);
                _offset += bytesToCopy;
                return bytesToCopy;
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        private sealed class CallbackOutputStream : Stream
        {
            private readonly Action<byte[], int, int> _write;

            public CallbackOutputStream(Action<byte[], int, int> write)
            {
                _write = write;
            }

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count)
            {
                _write(buffer, offset, count);
            }
        }
    }
}
