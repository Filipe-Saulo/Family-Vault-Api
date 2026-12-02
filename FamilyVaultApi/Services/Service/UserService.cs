using FamilyVaultApi.Common;
using FamilyVaultApi.Common.Validators;
using FamilyVaultApi.Exceptions;
using FamilyVaultApi.Models.Dto.Requests.Account;
using FamilyVaultApi.Models.Dto.Requests.User;
using FamilyVaultApi.Models.Dto.Responses.User;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Services.IService;
using FamilyVaultApi.Resources;
using Microsoft.AspNetCore.Identity;
using System.Security;
using System.Security.Claims;

namespace FamilyVaultApi.Services.Service
{
    public class UserService : IUserService
    {

        private readonly IUserRepository _userRepository;
        private readonly IIdentityService _identityService;
        private readonly IAccountRepository _accountRepository;
        private readonly IPhoneNumberService _phoneNumberService;

        public UserService(IUserRepository userRepository, IIdentityService identityService, IAccountRepository accountRepository, IPhoneNumberService phoneNumberService)
        {
            _userRepository = userRepository;
            _identityService = identityService;
            _accountRepository = accountRepository;
            _phoneNumberService = phoneNumberService;
        }

        public async Task<UserResponseDto> CreateUserAsync(CreateUserRequestDto dto)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            var errors = new List<IdentityError>();

            if (dto.Password != dto.PasswordConfirm)
                errors.Add(new IdentityError { Code = "PasswordMismatch", Description = Messages.PasswordsDoNotMatch });

            var account = new CreateAccountRequestDto
            {
                Email = dto.Email,
                PhoneNumber = dto.PhoneNumber,
                Password = dto.Password,
                PasswordConfirm = dto.PasswordConfirm,
                FirstName = dto.FirstName,
                LastName = dto.LastName,
                Age = dto.Age
            };

            string login;

            if (dto.Role == "Administrator")
            {
                if (!string.IsNullOrEmpty(dto.PhoneNumber))
                    throw new BadRequestException(Messages.AdminEmailOnly);

                if (string.IsNullOrEmpty(dto.Email))
                    throw new BadRequestException(Messages.EmailRequiredForAdmin);

                if (!EmailValidator.Validar(dto.Email))
                    errors.Add(new IdentityError { Code = "InvalidEmail", Description = Messages.InvalidEmail });

                if (await _accountRepository.EmailUserExistsAsync(dto.Email))
                    errors.Add(new IdentityError { Code = "DuplicateEmail", Description = Messages.EmailAlreadyRegistered });

                login = dto.Email;

                if (!errors.Any())
                    errors.AddRange(await _identityService.RegisterAdmin(account));
            }
            else if (dto.Role == "User")
            {
                if (string.IsNullOrEmpty(dto.PhoneNumber))
                    throw new BadRequestException(Messages.PhoneRequiredForUser);

                if (!_phoneNumberService.TryValidateAndFormat(dto.PhoneNumber, "BR", out var formatted))
                    throw new BadRequestException(Messages.InvalidPhone);

                if (await _accountRepository.PhoneExistsAsync(formatted!))
                    errors.Add(new IdentityError { Code = "DuplicatePhoneNumber", Description = Messages.PhoneAlreadyRegistered });

                if (!string.IsNullOrEmpty(dto.Email) && !EmailValidator.Validar(dto.Email))
                    errors.Add(new IdentityError { Code = "InvalidEmail", Description = Messages.InvalidEmail });

                if (!string.IsNullOrEmpty(dto.Email) && await _accountRepository.EmailUserExistsAsync(dto.Email))
                    errors.Add(new IdentityError { Code = "DuplicateEmail", Description = Messages.EmailAlreadyRegistered });

                login = formatted!;

                if (!errors.Any())
                    errors.AddRange(await _identityService.RegisterUser(account, formatted!));
            }
            else
            {
                throw new BadRequestException(Messages.RoleMustBeAdministratorOrUser);
            }

            if (errors.Any())
                throw new BadRequestException(string.Join(" | ", errors.Select(e => $"{e.Code}: {e.Description}")));

            var created = await _identityService.FindByNameAsync(login);
            if (created == null)
                throw new NotFoundException(Messages.EntityUser, login);

            return await _userRepository.GetByIdAsync(created.Id);
        }


        public async Task<PagedResult<UserResponseDto>> GetUsersAsync(UserQueryRequestDto query, ClaimsPrincipal? userClaims = null)
        {
            // A conta demo só lista os usuários da demo
            query.DemoOnly = userClaims.IsDemo();

            if (query.PageNumber <= 0) query.PageNumber = 1;
            if (query.PageSize <= 0) query.PageSize = 20;
            else if (query.PageSize > 100) query.PageSize = 100;

            return await _userRepository.GetAllUsersAsync(query);
        }

        public async Task<UserResponseDto> GetMeAsync(ClaimsPrincipal userClaims)
        {
            var currentUserId = userClaims?.FindFirst("uid")?.Value;
            if (string.IsNullOrWhiteSpace(currentUserId))
                throw new UnauthorizedAccessException(Messages.UserNotAuthenticated);

            return await _userRepository.GetByIdAsync(currentUserId);
        }

        public async Task<UserResponseDto> UpdateUserAsync(string userId, UpdateUserDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            if (userClaims?.Identity?.IsAuthenticated != true)
                throw new UnauthorizedAccessException(Messages.UserNotAuthenticated);

            await EnsureCanModifyUserAsync(userId, userClaims);

            if (dto.Currency != null)
                dto.Currency = NormalizeCurrency(dto.Currency);

            return await _userRepository.UpdateAsync(userId, dto);
        }

        // Só afeta o que for criado depois: o histórico e as recorrências mantêm a moeda delas
        public async Task UpdateMyCurrencyAsync(UpdateCurrencyDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            var currentUserId = userClaims?.FindFirst("uid")?.Value;
            if (string.IsNullOrWhiteSpace(currentUserId))
                throw new UnauthorizedAccessException(Messages.UserNotAuthenticated);

            await _userRepository.SetCurrencyAsync(currentUserId, NormalizeCurrency(dto.Currency));
        }

        private static string NormalizeCurrency(string? currency)
        {
            if (!Currencies.TryNormalize(currency, out var normalized))
                throw new BadRequestException(Messages.UnsupportedCurrency);

            return normalized;
        }

        public async Task DeleteUserAsync(string userId, ClaimsPrincipal userClaims)
        {
            if (userClaims?.Identity?.IsAuthenticated != true)
                throw new UnauthorizedAccessException(Messages.UserNotAuthenticated);

            await EnsureCanModifyUserAsync(userId, userClaims);

            if (await _userRepository.IsLastAdministratorAsync(userId))
                throw new ConflictException(Messages.CannotDeleteLastAdmin);

            await _userRepository.DeleteAsync(userId);
        }

        public async Task<UserResponseDto> ChangeRoleAsync(string userId, ChangeUserRoleDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            if (dto.Role != "Administrator" && dto.Role != "User")
                throw new BadRequestException(Messages.RoleMustBeAdministratorOrUser);

            if (userClaims.FindFirst("uid")?.Value == userId)
                throw new BadRequestException(Messages.CannotChangeOwnRole);

            var user = await _identityService.FindByIdAsync(userId);
            if (user == null)
                throw new NotFoundException(Messages.EntityUser, userId);

            var (isAdmin, isUser) = await _identityService.GetRolesAsync(user);
            var toAdmin = dto.Role == "Administrator";
            var alreadyInRole = toAdmin ? isAdmin : (isUser && !isAdmin);

            if (alreadyInRole)
                return await _userRepository.GetByIdAsync(userId);

            if (isAdmin && await _userRepository.IsLastAdministratorAsync(userId))
                throw new ConflictException(Messages.CannotDemoteLastAdmin);

            string? newEmail = null;
            string? newPhone = null;
            string login;

            if (toAdmin)
            {
                if (string.IsNullOrEmpty(user.Email))
                    newEmail = await ValidateNewEmailAsync(dto.Email);

                login = newEmail ?? user.Email!;
            }
            else
            {
                if (string.IsNullOrEmpty(user.PhoneNumber))
                    newPhone = await ValidateNewPhoneAsync(dto.PhoneNumber);

                login = newPhone ?? user.PhoneNumber!;
            }

            await _userRepository.ChangeRoleAsync(user, dto.Role, login, newEmail, newPhone);
            await _identityService.RevokeRefreshTokensAsync(user);

            return await _userRepository.GetByIdAsync(userId);
        }

        private async Task<string> ValidateNewEmailAsync(string? email)
        {
            // vira UserName: com espaço sobrando, o login por e-mail não encontraria a conta
            email = email?.Trim();

            if (string.IsNullOrEmpty(email))
                throw new BadRequestException(Messages.EmailRequiredForAdmin);

            if (!EmailValidator.Validar(email))
                throw new BadRequestException(Messages.InvalidEmail);

            if (await _accountRepository.EmailUserExistsAsync(email))
                throw new BadRequestException(Messages.EmailAlreadyRegistered);

            return email;
        }

        private async Task<string> ValidateNewPhoneAsync(string? phone)
        {
            if (string.IsNullOrEmpty(phone))
                throw new BadRequestException(Messages.PhoneRequiredForUser);

            if (!_phoneNumberService.TryValidateAndFormat(phone, "BR", out var formatted))
                throw new BadRequestException(Messages.InvalidPhone);

            if (await _accountRepository.PhoneExistsAsync(formatted!))
                throw new BadRequestException(Messages.PhoneAlreadyRegistered);

            return formatted!;
        }

        // Administrator mexe em qualquer usuário; ManageUsers, em si e em contas que não são Administrator; os demais, só em si.
        private async Task EnsureCanModifyUserAsync(string userId, ClaimsPrincipal userClaims)
        {
            var currentUserId = userClaims.FindFirst("uid")?.Value;

            if (userClaims.IsInRole("Administrator") || currentUserId == userId)
                return;

            var hasManagePermission = userClaims.HasClaim(AppClaimTypes.Permission, nameof(PermissionCode.ManageUsers));
            if (!hasManagePermission || await _userRepository.IsAdministratorAsync(userId))
                throw new SecurityException(Messages.ForbiddenResource);
        }

        public async Task<List<PermissionCode>> GetPermissionsAsync(string userId, ClaimsPrincipal? userClaims = null)
        {
            // Para a conta demo, usuário de fora da demo não existe
            if (userClaims.IsDemo() && !await _userRepository.IsDemoUserAsync(userId))
                throw new NotFoundException(Messages.EntityUser, userId);

            return await _userRepository.GetPermissionsAsync(userId);
        }

        public async Task GrantPermissionAsync(string userId, PermissionCode permission)
        {
            // o JSON aceita qualquer número (ex.: 99); sem isso ele viraria claim
            if (!Enum.IsDefined(permission))
                throw new BadRequestException(Messages.InvalidPermission);

            await _userRepository.GrantPermissionAsync(userId, permission);
        }

        public async Task RevokePermissionAsync(string userId, PermissionCode permission)
        {
            await _userRepository.RevokePermissionAsync(userId, permission);
        }

    }
}
