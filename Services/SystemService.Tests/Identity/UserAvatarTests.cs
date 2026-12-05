using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.DTOs.Identity.Users;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Identity;
using SystemService.BLL.Services.Identity.Implementations;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Repositories.Identity.Interfaces;
using Xunit;

namespace SystemService.Tests.Identity
{
    public class UserAvatarTests
    {
        private sealed class InMemoryMediaStorage : IMediaStorage
        {
            public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

            public async Task SaveAsync(string key, Stream content, CancellationToken ct = default)
            {
                using var ms = new MemoryStream();
                await content.CopyToAsync(ms, ct);
                Files[key] = ms.ToArray();
            }

            public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
            {
                if (!Files.TryGetValue(key, out var bytes)) return Task.FromResult<Stream?>(null);
                return Task.FromResult<Stream?>(new MemoryStream(bytes, writable: false));
            }

            public Task DeleteAsync(string key, CancellationToken ct = default)
            {
                Files.Remove(key);
                return Task.CompletedTask;
            }
        }

        private sealed class FakeUserRepository : IUserRepository
        {
            private readonly User? _user;
            private readonly bool _failOnUpdate;

            public FakeUserRepository(User? user, bool failOnUpdate = false)
            {
                _user = user;
                _failOnUpdate = failOnUpdate;
            }

            public Task<User?> GetUserWithRolesAsync(int userId, CancellationToken cancellationToken = default)
                => Task.FromResult(_user?.UserId == userId ? _user : null);

            public Task UpdateAsync(User user, CancellationToken cancellationToken = default)
            {
                if (_failOnUpdate) throw new InvalidOperationException("DB down");
                return Task.CompletedTask;
            }

            public Task<User?> GetByUserCodeAsync(string userCode, CancellationToken cancellationToken = default) => Task.FromResult<User?>(null);
            public Task<User?> GetByIdAsync(int id, CancellationToken cancellationToken = default) => Task.FromResult(_user?.UserId == id ? _user : null);
            public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult<User?>(null);
            public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult(false);
            public Task AddAsync(User user, CancellationToken cancellationToken = default) => Task.CompletedTask;
            public Task<(List<User> Items, int TotalCount)> GetPagedUsersAsync(string? searchTerm, int pageNumber, int pageSize, CancellationToken cancellationToken = default) => Task.FromResult((new List<User>(), 0));
            public Task<int> GetTotalUsersCountAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
            public Task<int> CountUsersInRoleAsync(string roleName, CancellationToken cancellationToken = default) => Task.FromResult(0);
            public Task UpdateUserRolesAsync(int userId, IEnumerable<int> roleIds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        }

        private static byte[] MakeMinimalPng(int width = 512, int height = 512)
        {
            var bytes = new byte[32];
            byte[] sig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            sig.CopyTo(bytes, 0);
            bytes[12] = (byte)'I';
            bytes[13] = (byte)'H';
            bytes[14] = (byte)'D';
            bytes[15] = (byte)'R';
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16, 4), width);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20, 4), height);
            return bytes;
        }

        private static byte[] MakeMinimalWebp(int width = 512, int height = 512)
        {
            var bytes = new byte[32];
            bytes[0] = (byte)'R'; bytes[1] = (byte)'I'; bytes[2] = (byte)'F'; bytes[3] = (byte)'F';
            bytes[8] = (byte)'W'; bytes[9] = (byte)'E'; bytes[10] = (byte)'B'; bytes[11] = (byte)'P';
            bytes[12] = (byte)'V'; bytes[13] = (byte)'P'; bytes[14] = (byte)'8'; bytes[15] = (byte)'X';
            int w = width - 1;
            int h = height - 1;
            bytes[24] = (byte)(w & 0xFF);
            bytes[25] = (byte)((w >> 8) & 0xFF);
            bytes[26] = (byte)((w >> 16) & 0xFF);
            bytes[27] = (byte)(h & 0xFF);
            bytes[28] = (byte)((h >> 8) & 0xFF);
            bytes[29] = (byte)((h >> 16) & 0xFF);
            return bytes;
        }

        private static User MakeUser(int userId = 7, string? existingAvatarUrl = null) => new()
        {
            UserId = userId,
            FullName = "Nguyen Van A",
            Email = "user@adpp.io.vn",
            AvatarUrl = existingAvatarUrl,
            IsActive = true,
            IsEmailVerified = true,
            UserRoles = new List<UserRole>
            {
                new() { Role = new Role { RoleName = "Debater" } }
            }
        };

        [Fact]
        public async Task UploadMyAvatar_ValidWebp_SavesFileUpdatesUrlAndDeletesPreviousOnlyAfterDbSave()
        {
            var storage = new InMemoryMediaStorage();
            var oldFile = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.webp";
            var oldKey = UserAvatars.BuildStorageKey(7, oldFile);
            storage.Files[oldKey] = new byte[] { 1, 2, 3 };

            var user = MakeUser(7, UserAvatars.BuildUrl(7, oldFile));
            var svc = new UserService(new FakeUserRepository(user), storage);
            var webp = MakeMinimalWebp(512, 512);

            await using var stream = new MemoryStream(webp);
            var res = await svc.UploadMyAvatarAsync(7, "image/webp", webp.Length, stream);

            Assert.True(res.Success);
            Assert.NotNull(res.Data?.AvatarUrl);
            Assert.StartsWith("/api/users/7/avatar/", res.Data!.AvatarUrl);
            Assert.EndsWith(".webp", res.Data.AvatarUrl);
            Assert.False(storage.Files.ContainsKey(oldKey));
            Assert.Single(storage.Files);

            // Verify OpenAvatarAsync serves it back
            var fileName = res.Data.AvatarUrl!.Substring("/api/users/7/avatar/".Length);
            var opened = await svc.OpenAvatarAsync(7, fileName);
            Assert.NotNull(opened);
            Assert.Equal("image/webp", opened!.Value.ContentType);
        }

        [Fact]
        public async Task UploadMyAvatar_Over50MB_RejectedWithVietnameseError()
        {
            var storage = new InMemoryMediaStorage();
            var svc = new UserService(new FakeUserRepository(MakeUser(7)), storage);

            await using var stream = new MemoryStream(MakeMinimalPng());
            var res = await svc.UploadMyAvatarAsync(7, "image/png", UserAvatars.MaxBytes + 1, stream);

            Assert.False(res.Success);
            Assert.Equal("Dung lượng ảnh không được vượt quá 50 MB.", res.Message);
            Assert.Empty(storage.Files);
        }

        [Fact]
        public async Task UploadMyAvatar_SpoofedMagicBytes_Rejected()
        {
            var storage = new InMemoryMediaStorage();
            var svc = new UserService(new FakeUserRepository(MakeUser(7)), storage);

            var fakeBytes = System.Text.Encoding.UTF8.GetBytes("not-actually-a-jpeg-file");
            await using var stream = new MemoryStream(fakeBytes);
            var res = await svc.UploadMyAvatarAsync(7, "image/jpeg", fakeBytes.Length, stream);

            Assert.False(res.Success);
            Assert.Equal("Định dạng ảnh không được hỗ trợ.", res.Message);
            Assert.Empty(storage.Files);
        }

        [Fact]
        public async Task UploadMyAvatar_ExceedsMaxPixels_Rejected()
        {
            var storage = new InMemoryMediaStorage();
            var svc = new UserService(new FakeUserRepository(MakeUser(7)), storage);

            var bombPng = MakeMinimalPng(10000, 5000); // 50 MP > 40 MP limit
            await using var stream = new MemoryStream(bombPng);
            var res = await svc.UploadMyAvatarAsync(7, "image/png", bombPng.Length, stream);

            Assert.False(res.Success);
            Assert.Equal("Không thể xử lý ảnh. Vui lòng chọn ảnh khác.", res.Message);
            Assert.Empty(storage.Files);
        }

        [Fact]
        public async Task UploadMyAvatar_DbSaveFails_KeepsOldAvatarAndCleansUpNewFile()
        {
            var storage = new InMemoryMediaStorage();
            var oldFile = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb.png";
            var oldKey = UserAvatars.BuildStorageKey(7, oldFile);
            storage.Files[oldKey] = new byte[] { 9, 8, 7 };

            var user = MakeUser(7, UserAvatars.BuildUrl(7, oldFile));
            var svc = new UserService(new FakeUserRepository(user, failOnUpdate: true), storage);
            var png = MakeMinimalPng(256, 256);

            await using var stream = new MemoryStream(png);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.UploadMyAvatarAsync(7, "image/png", png.Length, stream));

            // Old avatar must remain intact; orphan new file must be deleted
            Assert.True(storage.Files.ContainsKey(oldKey));
            Assert.Single(storage.Files);
        }

        [Fact]
        public async Task UpdateMyProfile_WhenAvatarUrlOmitted_PreservesExistingAvatar()
        {
            var existing = "/api/users/7/avatar/cccccccccccccccccccccccccccccccc.webp";
            var user = MakeUser(7, existing);
            var svc = new UserService(new FakeUserRepository(user));

            var res = await svc.UpdateMyProfileAsync(7, new UpdateProfileRequest
            {
                FullName = "Updated Name",
                AvatarUrl = null
            });

            Assert.True(res.Success);
            Assert.Equal(existing, res.Data?.AvatarUrl);
        }
    }
}
