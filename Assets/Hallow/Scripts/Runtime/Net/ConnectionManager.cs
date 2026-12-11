using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Hallow.Net
{
    /// <summary>Host / join over LAN or a typed IP (Unity Transport, port 7777).
    /// Lives on the NetworkManager object in the MainMenu scene.</summary>
    [RequireComponent(typeof(NetworkManager))]
    public class ConnectionManager : MonoBehaviour
    {
        public const ushort Port = 7777;
        public const int MaxPlayers = 2;
        public const string MenuScene = "MainMenu";
        public const string GameScene = "Campus";

        public static ConnectionManager Instance { get; private set; }

        /// <summary>Message shown on the main menu after returning (kicked, host left...).</summary>
        public static string LastMessage;

        /// <summary>Address the host listens on: every network card by default (LAN play);
        /// automated tests use 127.0.0.1 so Windows does not ask for a firewall rule.</summary>
        public static string ListenAddress = "0.0.0.0";

        /// <summary>Single player (menu "PLAY"): a private host on 127.0.0.1 that refuses other
        /// clients; the match starts at once and a bot is the teammate.</summary>
        public static bool Solo { get; private set; }

        NetworkManager nm;
        UnityTransport utp;
        bool leaving;

        void Awake()
        {
            Instance = this;
            nm = GetComponent<NetworkManager>();
            utp = GetComponent<UnityTransport>();
            nm.NetworkConfig.ConnectionApproval = true;
            nm.ConnectionApprovalCallback = Approve;
            nm.OnClientDisconnectCallback += OnClientDisconnect;
        }

        void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
                Solo = false; // the session object is gone: the next game decides again
            }
            if (nm != null) nm.OnClientDisconnectCallback -= OnClientDisconnect;
        }

        public bool Host() => StartHosting(false);

        public bool HostSolo() => StartHosting(true);

        bool StartHosting(bool solo)
        {
            if (nm.IsListening) return false;
            Solo = solo;
            utp.SetConnectionData("127.0.0.1", Port, solo ? "127.0.0.1" : ListenAddress);
            if (!nm.StartHost())
            {
                Solo = false;
                LastMessage = "Serverni ochib bo'lmadi (7777-port band bo'lishi mumkin).";
                return false;
            }
            nm.SceneManager.LoadScene(GameScene, LoadSceneMode.Single);
            return true;
        }

        public bool Join(string address)
        {
            if (nm.IsListening) return false;
            Solo = false;
            address = string.IsNullOrWhiteSpace(address) ? "127.0.0.1" : address.Trim();
            if (!IPAddress.TryParse(address, out _))
            {
                LastMessage = "IP manzil noto'g'ri: " + address;
                return false;
            }
            utp.SetConnectionData(address, Port);
            if (!nm.StartClient())
            {
                LastMessage = "Ulanib bo'lmadi.";
                return false;
            }
            return true;
        }

        void Approve(NetworkManager.ConnectionApprovalRequest req, NetworkManager.ConnectionApprovalResponse resp)
        {
            bool self = req.ClientNetworkId == NetworkManager.ServerClientId;
            bool full = nm.ConnectedClientsIds.Count >= MaxPlayers;
            bool closed = Solo && !self; // a single-player game takes no guests
            resp.Approved = !full && !closed;
            resp.CreatePlayerObject = false; // GameManager spawns players in the Campus scene
            resp.Reason = closed ? "Bu bir kishilik o'yin." : full ? "Server to'la (2/2)." : string.Empty;
        }

        void OnClientDisconnect(ulong clientId)
        {
            if (leaving || nm == null) return;
            // a client that lost its server (or was refused) goes back to the menu
            if (!nm.IsServer && (clientId == nm.LocalClientId || clientId == NetworkManager.ServerClientId))
            {
                LastMessage = string.IsNullOrEmpty(nm.DisconnectReason) ? "Server bilan aloqa uzildi." : nm.DisconnectReason;
                ReturnToMenu();
            }
        }

        /// <summary>Shut the session down and reload the main menu (fresh NetworkManager).</summary>
        public void ReturnToMenu()
        {
            if (leaving) return;
            leaving = true;
            StartCoroutine(Leave());
        }

        IEnumerator Leave()
        {
            if (nm.IsListening) nm.Shutdown();
            while (nm.ShutdownInProgress) yield return null;
            Solo = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Destroy(gameObject);
            SceneManager.LoadScene(MenuScene);
        }

        /// <summary>IPv4 addresses of this PC that a friend on the LAN can type in.</summary>
        public static List<string> LocalAddresses()
        {
            var list = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string s = ua.Address.ToString();
                        if (s.StartsWith("169.254.")) continue;
                        if (!list.Contains(s)) list.Add(s);
                    }
                }
            }
            catch (System.Exception)
            {
                // some platforms do not allow interface enumeration
            }
            if (list.Count == 0) list.Add("127.0.0.1");
            return list;
        }
    }
}
