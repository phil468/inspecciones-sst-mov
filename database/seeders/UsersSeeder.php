<?php

namespace Database\Seeders;

use Illuminate\Database\Seeder;
use App\Models\User;
use App\Models\Role;

class UsersSeeder extends Seeder
{
    public function run(): void
    {
        $password = env('ADMIN_INITIAL_PASSWORD');

        if (!$password) {
            throw new \RuntimeException('Define ADMIN_INITIAL_PASSWORD en .env');
        }

        // Crear usuario administrador inicial
        $user = User::firstOrCreate(
            ['email' => 'john.delacruz@movitecnica.com.pe'],
            [
                'name' => 'John De La Cruz',
                'activo' => 1,
                'password' => $password,
            ]
        );

        // Asignar rol de Administrador
        $adminRole = Role::where('name', 'Administrador')->first();
        if ($adminRole && !$user->roles()->where('role_id', $adminRole->id)->exists()) {
            $user->roles()->attach($adminRole->id);
        }

        $this->command->info('Usuario administrador creado exitosamente');
    }
}
