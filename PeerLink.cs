using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using ScheduleOne.Networking;
using ScheduleOne.PlayerScripts;
using Steamworks;
using UnityEngine;

namespace ScheduleOneVR
{
    // Independent of FishNet serialization. Steam authenticated sender + lobby
    // membership + exact player code + object id are required in both directions.
    internal sealed class PeerLink
    {
        const int Channel = 0x535652;
        const string Key = "s1vr.pose.v1";
        readonly byte[] data = new byte[PeerPose.Size];
        readonly Dictionary<ulong,Peer> peers = new Dictionary<ulong,Peer>();
        Il2CppStructArray<IntPtr> incoming;
        uint nonce, serial;
        ulong lobbyId;
        float nextScan, nextSend;
        bool failed, mismatch, sendWarning;

        internal sealed class Peer
        {
            internal Player AvatarOwner;
            internal int ObjectId;
            internal uint Token;
            internal PeerPose Pose;
            internal bool Received;
            internal bool Current(ulong steam) => AvatarOwner && AvatarOwner.IsSpawned &&
                !AvatarOwner.IsOwner && !AvatarOwner.IsLocalPlayer && AvatarOwner != Player.Local &&
                AvatarOwner.ObjectId == ObjectId && Matches(AvatarOwner,steam);
        }

        static bool Matches(Player player, ulong steam) => steam != 0 &&
            ulong.TryParse(player.PlayerCode, out ulong code) && code == steam;

        internal void Reset()
        {
            var previous = lobbyId;
            lobbyId = 0;
            nonce = serial = 0;
            nextScan = nextSend = 0;
            foreach (var key in peers.Keys) Close(key);
            peers.Clear();
            RemoteIK.Clear();
            if (previous == 0) return;
            try
            {
                if (Lobby.InstanceExists && Lobby.Instance && Lobby.Instance.LobbyID == previous &&
                    Lobby.Instance.IsInLobby)
                    SteamMatchmaking.SetLobbyMemberData(new CSteamID(previous),Key,"");
            }
            catch (Exception e) { Game.Log?.Invoke("Pose advertisement cleanup: " + e.Message); }
        }

        internal void Tick(Camera camera, VRHands hands, bool blocked)
        {
            if (failed) return;
            try
            {
                var p = LocalPlayerScope.Current;
                var lobby = Lobby.InstanceExists ? Lobby.Instance : null;
                if (!p || !lobby || !lobby.IsInLobby || lobby.LobbyID == 0 || lobby.PlayerCount < 2 ||
                    !p.IsSpawned || !p.IsOwner)
                {
                    if (lobbyId != 0) Reset();
                    return;
                }
                if (lobbyId != lobby.LobbyID)
                {
                    Reset();
                    var me = SteamUser.GetSteamID();
                    if (!Matches(p,me.m_SteamID))
                    {
                        if (!mismatch) Game.Log("Pose sharing idle: local PlayerCode does not match Steam identity.");
                        mismatch = true;
                        return;
                    }
                    lobbyId = lobby.LobbyID;
                    nonce = (uint)RandomNumberGenerator.GetInt32(1,int.MaxValue);
                    incoming ??= new Il2CppStructArray<IntPtr>(1);
                    SteamMatchmaking.SetLobbyMemberData(new CSteamID(lobbyId), Key, $"{p.ObjectId}/{nonce}");
                    Game.Info("Optional VR pose sharing advertised to current Steam lobby.");
                }
                float now = Time.unscaledTime;
                if (now >= nextScan)
                {
                    nextScan = now + .5f;
                    RefreshPeers();
                }
                Receive(now);
                if (blocked || !hands.Left.Valid || !hands.Right.Valid || now < nextSend ||
                    peers.Count == 0 || !RoomScale.Allowed(p, Game.View)) return;
                nextSend = now + .05f;
                var sample = PeerPose.Capture(p.transform,camera.transform,hands);
                if (!sample.Valid) return;
                sample.Sequence = ++serial;
                var pin = GCHandle.Alloc(data,GCHandleType.Pinned);
                try
                {
                    foreach (var pair in peers)
                    {
                        var peer = pair.Value;
                        if (!peer.Current(pair.Key)) continue;
                        var id = new SteamNetworkingIdentity();
                        id.SetSteamID64(pair.Key);
                        sample.Write(data,nonce,peer.Token);
                        // Unreliable, no Nagle. Do not send reliable queues of old poses.
                        var result = SteamNetworkingMessages.SendMessageToUser(ref id,
                            pin.AddrOfPinnedObject(), (uint)data.Length, 1, Channel);
                        if ((int)result != 1 && !sendWarning)
                        {
                            Game.Log("Steam pose send returned " + result);
                            sendWarning = true;
                        }
                    }
                }
                finally { pin.Free(); }
            }
            catch (Exception e)
            {
                failed = true;
                Game.Log("Optional Steam poses disabled for this session: " + e);
                Reset();
            }
        }

        static void Close(ulong steam)
        {
            try
            {
                var id = new SteamNetworkingIdentity();
                id.SetSteamID64(steam);
                SteamNetworkingMessages.CloseChannelWithUser(ref id, Channel);
            }
            catch (Exception e) { Game.Log?.Invoke("Steam pose channel cleanup: " + e.Message); }
        }

        void RefreshPeers()
        {
            var lobby = new CSteamID(lobbyId);
            var seen = new HashSet<ulong>();
            int n = Math.Min(32,SteamMatchmaking.GetNumLobbyMembers(lobby));
            var players = Player.PlayerList;
            for (int i = 0; i < n && players != null; ++i)
            {
                var user = SteamMatchmaking.GetLobbyMemberByIndex(lobby,i);
                ulong steam = user.m_SteamID;
                var ad = SteamMatchmaking.GetLobbyMemberData(lobby,user,Key);
                if (string.IsNullOrEmpty(ad) || ad.Length > 32) continue;
                var parts = ad.Split('/');
                if (parts.Length != 2 || !int.TryParse(parts[0],out int objectId) ||
                    !uint.TryParse(parts[1],out uint token) || token == 0) continue;
                for (int j = 0; j < players.Count; ++j)
                {
                    var other = players[j];
                    if (!other || other.IsOwner || other.IsLocalPlayer || other == Player.Local ||
                        !other.IsSpawned || other.ObjectId != objectId || !Matches(other,steam)) continue;
                    seen.Add(steam);
                    if (!peers.TryGetValue(steam,out var old) || old.Token != token ||
                        old.AvatarOwner != other || old.ObjectId != objectId)
                    {
                        peers[steam] = new Peer { AvatarOwner = other, Token = token, ObjectId = objectId };
                        Game.Info("Matched a Steam lobby peer for optional VR poses.");
                    }
                    break;
                }
            }
            foreach (var key in new List<ulong>(peers.Keys))
                if (!seen.Contains(key)) { Close(key); peers.Remove(key); }
            RemoteIK.Refresh(peers);
        }

        void Receive(float now)
        {
            for (int i=0; i<12; ++i)
            {
                if (SteamNetworkingMessages.ReceiveMessagesOnChannel(Channel,incoming,1) != 1) break;
                var ptr = incoming[0];
                if (ptr == IntPtr.Zero) break;
                try
                {
                    var msg = SteamNetworkingMessage_t.FromIntPtr(ptr);
                    if (msg.m_cbSize != PeerPose.Size || msg.m_pData == IntPtr.Zero) continue;
                    ulong sender = msg.m_identityPeer.GetSteamID64();
                    if (!peers.TryGetValue(sender,out var peer) || !peer.Current(sender)) continue;
                    Marshal.Copy(msg.m_pData,data,0,data.Length);
                    if (!PeerPose.Read(data,peer.Token,nonce,out var sample) ||
                        (peer.Received && unchecked((int)(sample.Sequence - peer.Pose.Sequence)) <= 0)) continue;
                    float gap = now - peer.Pose.Arrived;
                    if (peer.Received && gap < .25f) sample.Smooth(peer.Pose,1-Mathf.Exp(-24f*Mathf.Max(gap,.01f)));
                    if (!peer.Received) Game.Info("Received a validated VR peer pose.");
                    sample.Arrived = now;
                    peer.Pose = sample;
                    peer.Received = true;
                }
                finally { SteamNetworkingMessage_t.Release(ptr); }
            }
        }
    }
}
