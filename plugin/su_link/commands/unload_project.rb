require_relative 'base'

module SketchupLink
  module Commands
    # Removes a project's PanelContainers (and their panels) from the active SketchUp model
    # without notifying the server, so the project stays intact in PostgreSQL.
    class UnloadProject < Base
      def execute(request)
        require_keys_with_optional(request, %w[command project_id session_token], %w[project_name])
        authenticate(request)

        project_id = request['project_id']
        project_name = request['project_name']
        validate_id!(project_id, 'project id')
        raise ArgumentError, 'project_name must be a string.' unless project_name.nil? || project_name.is_a?(String)

        model = Sketchup.active_model
        registry = SketchupLink.object_registry
        targets = registry.root_containers.select do |container|
          container.entity(model) && ProjectSync.project_of(container, model) == project_id
        end

        container_count = 0
        panel_count = 0

        if !targets.empty? || ProjectSync.active_project_id(model) == project_id
          entities_to_remove = targets.flat_map { |c| [c] + c.descendants }
                                      .map { |obj| obj.entity(model) }
                                      .compact
          if model.respond_to?(:active_path=) && model.active_path&.any? { |e| entities_to_remove.include?(e) }
            model.active_path = nil
          end

          model.start_operation("Unload project #{project_name || project_id}", true)
          begin
            targets.each do |container|
              all = [container] + container.descendants
              container_count += all.count { |obj| obj.is_a?(PanelContainer) }
              panel_count += all.count { |obj| obj.is_a?(Panel) }
              registry.delete(container.id, notify: false, start_operation: false)
            end
            ProjectSync.deactivate(model, project_id)
            model.commit_operation
          rescue StandardError
            model.abort_operation
            registry.reload_from_model(model)
            raise
          end
        end

        response(
          'unload_project',
          project_id: project_id,
          container_count: container_count,
          panel_count: panel_count
        )
      end
    end
  end
end
