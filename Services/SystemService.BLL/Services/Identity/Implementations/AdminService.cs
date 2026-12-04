using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity.Admin;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Repositories.Debate.Interfaces;
using SystemService.DAL.Repositories.Identity.Interfaces;

namespace SystemService.BLL.Services.Identity.Implementations
{
    public class AdminService : IAdminService
    {
        private readonly IUserRepository _userRepository;
        private readonly IRoleRepository _roleRepository;
        private readonly IDebateRepository _debateRepository;
        private readonly ITopicRepository _topicRepository;
        private readonly SystemDbContext? _db;
        private readonly IAuditMonitoringService? _auditMonitoring;

        public AdminService(
            IUserRepository userRepository,
            IRoleRepository roleRepository,
            IDebateRepository debateRepository,
            ITopicRepository topicRepository,
            SystemDbContext? db = null,
            IAuditMonitoringService? auditMonitoring = null)
        {
            _userRepository = userRepository;
            _roleRepository = roleRepository;
            _debateRepository = debateRepository;
            _topicRepository = topicRepository;
            _db = db;
            _auditMonitoring = auditMonitoring;
        }

        public async Task<ApiResponse<PagedResult<AdminUserListItemDto>>> GetUsersAsync(
            string? searchTerm, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
        {
            var page = pageNumber < 1 ? 1 : pageNumber;
            var size = pageSize < 1 ? 10 : (pageSize > 100 ? 100 : pageSize);

            var (users, totalCount) = await _userRepository.GetPagedUsersAsync(searchTerm, page, size, cancellationToken);

            var userDtos = users.Select(u => new AdminUserListItemDto
            {
                UserId = u.UserId,
                UserCode = u.UserCode,
                FullName = u.FullName,
                Email = u.Email,
                PhoneNumber = u.PhoneNumber,
                AvatarUrl = u.AvatarUrl,
                IsEmailVerified = u.IsEmailVerified,
                IsActive = u.IsActive,
                CreatedAt = u.CreatedAt,
                Roles = u.UserRoles.Select(ur => ur.Role.RoleName).ToList()
            }).ToList();

            var result = new PagedResult<AdminUserListItemDto>
            {
                Items = userDtos,
                TotalCount = totalCount,
                PageNumber = page,
                PageSize = size
            };

            return ApiResponse<PagedResult<AdminUserListItemDto>>.SuccessResponse(result, "Users retrieved successfully.");
        }

        public async Task<ApiResponse<AdminUserListItemDto>> GetUserByIdAsync(
            int userId, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetUserWithRolesAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<AdminUserListItemDto>.FailureResponse("User not found.");
            }

            var dto = new AdminUserListItemDto
            {
                UserId = user.UserId,
                UserCode = user.UserCode,
                FullName = user.FullName,
                Email = user.Email,
                PhoneNumber = user.PhoneNumber,
                AvatarUrl = user.AvatarUrl,
                IsEmailVerified = user.IsEmailVerified,
                IsActive = user.IsActive,
                CreatedAt = user.CreatedAt,
                Roles = user.UserRoles.Select(ur => ur.Role.RoleName).ToList()
            };

            return ApiResponse<AdminUserListItemDto>.SuccessResponse(dto);
        }

        public async Task<ApiResponse<object>> UpdateUserStatusAsync(
            int currentAdminId, int targetUserId, UpdateUserStatusRequest request, CancellationToken cancellationToken = default)
        {
            // Business Rule: Admin cannot deactivate their own account
            if (currentAdminId == targetUserId && !request.IsActive)
            {
                return ApiResponse<object>.FailureResponse("You cannot deactivate your own admin account.");
            }

            var user = await _userRepository.GetByIdAsync(targetUserId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<object>.FailureResponse("User not found.");
            }

            user.IsActive = request.IsActive;
            user.UpdatedAt = DateTime.UtcNow;

            await _userRepository.UpdateAsync(user, cancellationToken);

            var message = request.IsActive ? "User account activated successfully." : "User account deactivated successfully.";
            return ApiResponse<object>.SuccessResponse(new { }, message);
        }

        public async Task<ApiResponse<List<RoleDto>>> GetRolesAsync(CancellationToken cancellationToken = default)
        {
            var roles = await _roleRepository.GetAllRolesAsync(cancellationToken);
            var dtos = roles.Select(r => new RoleDto
            {
                RoleId = r.RoleId,
                RoleName = r.RoleName,
                Description = r.Description
            }).ToList();

            return ApiResponse<List<RoleDto>>.SuccessResponse(dtos);
        }

        public async Task<ApiResponse<object>> AssignUserRolesAsync(
            int currentAdminId, int targetUserId, AssignRolesRequest request, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetUserWithRolesAsync(targetUserId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<object>.FailureResponse("User not found.");
            }

            var distinctRoleIds = (request?.RoleIds ?? new List<int>()).Distinct().ToList();
            if (distinctRoleIds.Count != 1)
            {
                return ApiResponse<object>.FailureResponse("Mỗi người dùng chỉ được gán duy nhất 1 vai trò.");
            }

            var allRoles = await _roleRepository.GetAllRolesAsync(cancellationToken);
            var validRoleIds = allRoles.Select(r => r.RoleId).ToHashSet();
            var adminRole = allRoles.FirstOrDefault(r => r.RoleName.Equals("Admin", StringComparison.OrdinalIgnoreCase));

            // Validate that provided role IDs exist
            if (distinctRoleIds.Any(id => !validRoleIds.Contains(id)))
            {
                return ApiResponse<object>.FailureResponse("One or more invalid Role IDs provided.");
            }

            // Business Rule: Admin cannot revoke their own Admin role
            if (adminRole != null)
            {
                bool userCurrentlyHasAdmin = user.UserRoles.Any(ur => ur.RoleId == adminRole.RoleId);
                bool willHaveAdmin = distinctRoleIds.Contains(adminRole.RoleId);

                if (userCurrentlyHasAdmin && !willHaveAdmin)
                {
                    if (currentAdminId == targetUserId)
                    {
                        return ApiResponse<object>.FailureResponse("Quản trị viên không thể tự gỡ bỏ quyền Quản trị viên của chính mình.");
                    }

                    int totalActiveAdmins = await _userRepository.CountUsersInRoleAsync("Admin", cancellationToken);
                    if (totalActiveAdmins <= 1)
                    {
                        return ApiResponse<object>.FailureResponse("Cannot remove Admin role. The system must have at least one active Admin.");
                    }
                }
            }

            var beforeRoles = user.UserRoles
                .Where(ur => ur.Role != null)
                .Select(ur => ur.Role.RoleName)
                .OrderBy(r => r)
                .ToList();
            var afterRoles = allRoles
                .Where(r => distinctRoleIds.Contains(r.RoleId))
                .Select(r => r.RoleName)
                .OrderBy(r => r)
                .ToList();

            if (_db != null && _db.Database.IsRelational())
            {
                await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);
                await _userRepository.UpdateUserRolesAsync(targetUserId, distinctRoleIds, cancellationToken);

                if (_auditMonitoring != null)
                {
                    var actor = await _db.Users
                        .AsNoTracking()
                        .Where(u => u.UserId == currentAdminId)
                        .Select(u => new { u.Email })
                        .FirstOrDefaultAsync(cancellationToken);

                    await _auditMonitoring.RecordAuditAsync(
                        actorUserId: currentAdminId,
                        actorEmail: actor?.Email,
                        actorRole: "Admin",
                        action: "USER_ROLE_UPDATED",
                        entityType: "User",
                        entityId: targetUserId.ToString(),
                        summary: $"Updated roles for {user.Email}: [{string.Join(", ", beforeRoles)}] -> [{string.Join(", ", afterRoles)}]",
                        details: new
                        {
                            targetUserId,
                            targetEmail = user.Email,
                            targetFullName = user.FullName,
                            beforeRoles,
                            afterRoles
                        },
                        saveChanges: true,
                        cancellationToken: cancellationToken);
                }

                await tx.CommitAsync(cancellationToken);
            }
            else
            {
                await _userRepository.UpdateUserRolesAsync(targetUserId, distinctRoleIds, cancellationToken);

                if (_auditMonitoring != null)
                {
                    await _auditMonitoring.RecordAuditAsync(
                        actorUserId: currentAdminId,
                        actorEmail: null,
                        actorRole: "Admin",
                        action: "USER_ROLE_UPDATED",
                        entityType: "User",
                        entityId: targetUserId.ToString(),
                        summary: $"Updated roles for {user.Email}: [{string.Join(", ", beforeRoles)}] -> [{string.Join(", ", afterRoles)}]",
                        details: new
                        {
                            targetUserId,
                            targetEmail = user.Email,
                            targetFullName = user.FullName,
                            beforeRoles,
                            afterRoles
                        },
                        saveChanges: true,
                        cancellationToken: cancellationToken);
                }
            }

            return ApiResponse<object>.SuccessResponse(new { }, "User roles updated successfully.");
        }

        public async Task<ApiResponse<DashboardStatsResponse>> GetDashboardStatsAsync(CancellationToken cancellationToken = default)
        {
            // Sequential on purpose: the repositories share one scoped DbContext, which rejects overlapping queries.
            var stats = new DashboardStatsResponse
            {
                TotalUsers = await _userRepository.GetTotalUsersCountAsync(cancellationToken),
                TotalDebateSessions = await _debateRepository.GetTotalDebateSessionsCountAsync(cancellationToken),
                TotalTopics = await _topicRepository.GetTotalTopicsCountAsync(cancellationToken)
            };

            return ApiResponse<DashboardStatsResponse>.SuccessResponse(stats, "Dashboard statistics retrieved successfully.");
        }
    }
}
