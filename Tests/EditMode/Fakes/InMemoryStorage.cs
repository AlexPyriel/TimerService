using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using GDF.LocalDataStorage;

namespace GDF.TimerService.Tests.EditMode.Fakes
{
    /// <summary>In-memory <see cref="ILocalDataStorage"/> fake for the timer tests; can simulate failing writes.</summary>
    internal sealed class InMemoryStorage : ILocalDataStorage
    {
        private readonly Dictionary<(Type, string), LocalData> _store = new();

        public event Action<Type> DataSaved;
        public event Action<Type> DataDeleted;
        public event Action AllDeleted;

        /// <summary>When set, every write throws like a full disk.</summary>
        internal bool FailSaves { get; set; }

        /// <summary>Number of successful writes.</summary>
        internal int SaveCount { get; private set; }

        public void Save<T>(T data) where T : LocalData => Save("", data);

        public void Save<T>(string slot, T data) where T : LocalData
        {
            if (FailSaves)
                throw new IOException("Disk full (test).");

            Type type = data?.GetType() ?? typeof(T);
            _store[(type, slot ?? string.Empty)] = Clone(data);
            SaveCount++;
            DataSaved?.Invoke(type);
        }

        public bool TryLoad<T>(out T data) where T : LocalData => TryLoad("", out data);

        public bool TryLoad<T>(string slot, out T data) where T : LocalData
        {
            if (_store.TryGetValue((typeof(T), slot ?? string.Empty), out LocalData stored) && stored is T typed)
            {
                data = Clone(typed);
                return true;
            }

            data = null;
            return false;
        }

        public ELocalDataStatus GetStatus<T>(string slot = "") where T : LocalData =>
            _store.ContainsKey((typeof(T), slot ?? string.Empty)) ? ELocalDataStatus.Available : ELocalDataStatus.Missing;

        public void Delete<T>() where T : LocalData => Delete<T>("");

        public void Delete<T>(string slot) where T : LocalData
        {
            _store.Remove((typeof(T), slot ?? string.Empty));
            DataDeleted?.Invoke(typeof(T));
        }

        public IEnumerable<string> ListSlots<T>() where T : LocalData
        {
            foreach (KeyValuePair<(Type, string), LocalData> pair in _store)
                if (pair.Key.Item1 == typeof(T))
                    yield return pair.Key.Item2;
        }

        public void DeleteAll()
        {
            _store.Clear();
            AllDeleted?.Invoke();
        }

        public UniTask SaveAsync<T>(T data, CancellationToken cancellationToken = default) where T : LocalData
        {
            Save(data);
            return UniTask.CompletedTask;
        }

        public UniTask SaveAsync<T>(string slot, T data, CancellationToken cancellationToken = default) where T : LocalData
        {
            Save(slot, data);
            return UniTask.CompletedTask;
        }

        public UniTask<(bool Found, T Data)> TryLoadAsync<T>(CancellationToken cancellationToken = default) where T : LocalData =>
            UniTask.FromResult<(bool, T)>((TryLoad(out T d), d));

        public UniTask<(bool Found, T Data)> TryLoadAsync<T>(string slot, CancellationToken cancellationToken = default) where T : LocalData =>
            UniTask.FromResult<(bool, T)>((TryLoad(slot, out T d), d));

        public UniTask DeleteAsync<T>(string slot = "", CancellationToken cancellationToken = default) where T : LocalData
        {
            Delete<T>(slot);
            return UniTask.CompletedTask;
        }

        public UniTask DeleteAllAsync(CancellationToken cancellationToken = default)
        {
            DeleteAll();
            return UniTask.CompletedTask;
        }

        // Real storage serializes, so a stored payload never shares references with the caller.
        private static T Clone<T>(T data) where T : LocalData =>
            data == null ? null : (T)UnityEngine.JsonUtility.FromJson(UnityEngine.JsonUtility.ToJson(data), data.GetType());
    }
}
