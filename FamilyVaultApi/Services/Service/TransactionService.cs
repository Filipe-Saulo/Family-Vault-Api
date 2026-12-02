using FamilyVaultApi.Common;
using FamilyVaultApi.Exceptions;
using FamilyVaultApi.Models.Dto.Requests.Transaction;
using FamilyVaultApi.Models.Dto.Responses.TransactionResponse;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Services.IService;
using FamilyVaultApi.Resources;
using System.Security;
using System.Security.Claims;

namespace FamilyVaultApi.Services.Service
{
    public class TransactionService : ITransactionService
    {
        private readonly ITransactionRepository _repository;
        private readonly ICategoryRepository _categoryRepository;
        private readonly ITransactionTypeRepository _transactionTypeRepository;

        public TransactionService(ITransactionRepository repository, ICategoryRepository categoryRepository, ITransactionTypeRepository transactionTypeRepository)
        {
            _repository = repository;
            _categoryRepository = categoryRepository;
            _transactionTypeRepository = transactionTypeRepository;
        }

        public async Task<TransactionResponseDto> CreateAsync(CreateTransactionDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            var isAdmin = userClaims.IsInRole("Administrator");

            if (!isAdmin)
            {
                dto.UserId = userClaims.FindFirst("uid")?.Value;
            }
            else if (string.IsNullOrEmpty(dto.UserId))
            {
                throw new BadRequestException(Messages.ProvideTransactionUserId);
            }
            else if (!await _repository.UserExistsAsync(dto.UserId))
            {
                throw new NotFoundException(Messages.EntityUser, dto.UserId);
            }

            await EnsureCategoryAllowsTransactionTypeAsync(dto.CategoryId, dto.TransactionTypeId);
            await EnsureCategoryAvailableToUserAsync(dto.CategoryId, dto.UserId);

            // Toda transação nasce na moeda atual do dono, venha ou não moeda no corpo
            var currency = await _repository.GetUserCurrencyAsync(dto.UserId!);
            if (!Currencies.HasValidDecimals(dto.Amount, currency))
                throw new BadRequestException(Messages.AmountDecimalsForCurrency(currency, Currencies.Decimals(currency)));

            return await _repository.AddAsync(dto, currency);
        }

        public async Task<PagedResult<TransactionResponseDto>> GetAllAsync(TransactionQueryRequestDto query, ClaimsPrincipal userClaims)
        {
            query ??= new TransactionQueryRequestDto();

            if (query.PageNumber <= 0) query.PageNumber = 1;
            if (query.PageSize <= 0) query.PageSize = 20;
            else if (query.PageSize > 100) query.PageSize = 100;

            // A conta demo é Administrator, mas só enxerga os usuários da demo
            query.DemoOnly = userClaims.IsDemo();

            var isAdmin = userClaims.IsInRole("Administrator");
            var hasManagePermission = userClaims.HasClaim(AppClaimTypes.Permission, nameof(PermissionCode.ManageTransactions));

            if (!isAdmin && !hasManagePermission)
            {
                var callerId = userClaims.FindFirst("uid")?.Value;
                if (string.IsNullOrEmpty(callerId))
                    throw new SecurityException(Messages.NoPermissionListTransactions);

                query.UserId = callerId;
            }

            return await _repository.GetAllAsync(query);
        }

        public async Task<TransactionResponseDto> UpdateAsync(int id, UpdateTransactionDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            await EnsureCanModifyTransactionAsync(id, userClaims);
            await EnsureCategoryAllowsTransactionTypeAsync(dto.CategoryId, dto.TransactionTypeId);

            var ownerUserId = await _repository.GetOwnerUserIdAsync(id);
            if (ownerUserId == null)
                throw new NotFoundException(Messages.EntityTransaction, id);

            await EnsureCategoryAvailableToUserAsync(dto.CategoryId, ownerUserId);

            return await _repository.UpdateAsync(id, dto);
        }

        public async Task DeleteAsync(int id, ClaimsPrincipal userClaims)
        {
            await EnsureCanModifyTransactionAsync(id, userClaims);
            await _repository.DeleteAsync(id);
        }

        private async Task EnsureCanModifyTransactionAsync(int transactionId, ClaimsPrincipal userClaims)
        {
            var isAdmin = userClaims.IsInRole("Administrator");
            var hasManagePermission = userClaims.HasClaim(AppClaimTypes.Permission, nameof(PermissionCode.ManageTransactions));

            if (isAdmin || hasManagePermission)
                return;

            var ownerUserId = await _repository.GetOwnerUserIdAsync(transactionId);
            if (ownerUserId == null)
                throw new NotFoundException(Messages.EntityTransaction, transactionId);

            var callerId = userClaims.FindFirst("uid")?.Value;
            if (callerId != ownerUserId)
                throw new SecurityException(Messages.NoPermissionEditTransaction);
        }

        // A categoria tem de ser global ou do usuário dono da transação
        private async Task EnsureCategoryAvailableToUserAsync(int categoryId, string? ownerUserId)
        {
            if (string.IsNullOrEmpty(ownerUserId) || !await _categoryRepository.IsAvailableToUserAsync(categoryId, ownerUserId))
                throw new BadRequestException(Messages.CategoryNotAvailable);
        }

        private async Task EnsureCategoryAllowsTransactionTypeAsync(int categoryId, int transactionTypeId)
        {
            var purpose = await _categoryRepository.GetPurposeCodeAsync(categoryId);
            if (purpose == null)
                throw new NotFoundException(Messages.EntityCategory, categoryId);

            var type = await _transactionTypeRepository.GetCodeAsync(transactionTypeId);
            if (type == null)
                throw new NotFoundException(Messages.EntityTransactionType, transactionTypeId);

            if (purpose.Value.ToString() != type.Value.ToString())
                throw new BadRequestException(Messages.TransactionTypePurposeMismatch);
        }
    }
}
